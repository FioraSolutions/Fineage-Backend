using Npgsql;

namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    /// <summary>
    /// On Login boot after a prior import, drop in-memory characters that normalized SQL no longer has
    /// (stale <c>store_snapshot</c> ghosts). Does not rewrite <c>store_snapshot</c> or allocation counters.
    /// </summary>
    void ReconcileInnerAgainstSqlOnOpen()
    {
        using var conn = _dataSource.OpenConnection();
        var liveIds = NormalizedStoreReader.ListAllCharacterStubs(conn).Select(stub => stub.Id).ToHashSet();
        var ghosts = _inner.ListAllInMemoryCharacterRefs().Where(r => !liveIds.Contains(r.CharacterId)).ToList();
        if (ghosts.Count == 0)
            return;

        foreach (var (account, characterId) in ghosts)
            _inner.EvictCharacter(account, characterId);

        FineageLogging.Write(
            "accounts",
            "information",
            "store_snapshot_ghosts_evicted_on_open",
            ("count", ghosts.Count),
            ("character_ids", string.Join(',', ghosts.Select(g => g.CharacterId))));
    }

    static List<CharacterRecord> OrderRosterRows(IEnumerable<CharacterRecord> rows) =>
        rows.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToList();

    void PurgeExpiredCharactersFromSql(string account, DateTimeOffset now)
    {
        using var conn = _dataSource.OpenConnection();
        foreach (int characterId in ListExpiredCharacterIds(conn, account, now))
        {
            if (TryHardDelete(account, characterId))
                FineageLogging.Write("accounts", "information", "character_purged",
                    ("account", account), ("character", characterId));
            else
                FineageLogging.Write("accounts", "warning", "character_purge_refused",
                    ("account", account), ("character", characterId));
        }
    }

    static IReadOnlyList<int> ListExpiredCharacterIds(NpgsqlConnection conn, string account, DateTimeOffset now)
    {
        var rows = NormalizedStoreReader.ListByAccount(conn, account);
        return rows
            .Where(r => r.ClanId == 0 && r.DeleteAt is { } at && at <= now)
            .Select(r => r.Id)
            .ToList();
    }

    void ReconcileAccountInnerAgainstSql(string account)
    {
        using var conn = _dataSource.OpenConnection();
        var rows = NormalizedStoreReader.ListByAccount(conn, account);
        ReconcileAccountInnerAgainstSql(account, rows);
    }

    /// <summary>
    /// Hydrates live SQL rows into <c>_inner</c> and evicts account-local ghosts missing from SQL.
    /// Re-verifies eviction candidates under <see cref="EnterPersist"/> so a concurrent <see cref="TryAddCharacter"/>
    /// is never dropped.
    /// </summary>
    void ReconcileAccountInnerAgainstSql(string account, IReadOnlyList<CharacterRecord> sqlRows)
    {
        using var conn = _dataSource.OpenConnection();
        var meta = NormalizedStoreReader.TryLoadAccountMetadata(conn, account);
        var liveIds = sqlRows.Select(r => r.Id).ToHashSet();
        foreach (var row in sqlRows)
            HydrateIntoMemory(row, meta);

        IReadOnlyList<int> ghostCandidates = _inner.ListCharacterIdsForAccount(account)
            .Where(id => !liveIds.Contains(id))
            .ToList();
        if (ghostCandidates.Count == 0)
            return;

        using (EnterPersist())
        {
            using var verifyConn = _dataSource.OpenConnection();
            foreach (int characterId in ghostCandidates)
            {
                if (NormalizedStoreReader.TryLoadById(verifyConn, account, characterId) is { } live)
                {
                    HydrateIntoMemory(live, meta);
                    continue;
                }

                _inner.EvictCharacter(account, characterId);
            }
        }
    }

    static bool IsUniqueNameViolation(PostgresException ex) =>
        ex.SqlState == PostgresErrorCodes.UniqueViolation
        && ex.ConstraintName?.Contains("name", StringComparison.OrdinalIgnoreCase) == true;
}
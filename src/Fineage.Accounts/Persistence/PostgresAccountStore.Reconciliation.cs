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
        var liveAccounts = new HashSet<string>(
            NormalizedStoreReader.ListAllAccountNames(conn),
            StringComparer.OrdinalIgnoreCase);
        var accountGhosts = _inner.ListAllInMemoryAccountNames()
            .Where(name => !liveAccounts.Contains(name))
            .ToList();
        foreach (string account in accountGhosts)
            _inner.EvictAccountMirror(account);

        var liveIds = NormalizedStoreReader.ListAllCharacterStubs(conn).Select(stub => stub.Id).ToHashSet();
        var ghosts = _inner.ListAllInMemoryCharacterRefs().Where(r => !liveIds.Contains(r.CharacterId)).ToList();
        foreach (var (account, characterId) in ghosts)
            _inner.EvictCharacter(account, characterId);

        int evicted = accountGhosts.Count + ghosts.Count;
        if (evicted == 0)
            return;

        FineageLogging.Write(
            "accounts",
            "information",
            "store_snapshot_ghosts_evicted_on_open",
            ("account_shells", accountGhosts.Count),
            ("character_ids", string.Join(',', ghosts.Select(g => g.CharacterId))));
    }

    static List<CharacterRecord> OrderRosterRows(IEnumerable<CharacterRecord> rows) =>
        rows.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToList();

    /// <returns><see langword="true"/> when at least one expired character was hard-deleted from SQL.</returns>
    bool PurgeExpiredCharactersFromSql(string account, DateTimeOffset now)
    {
        IReadOnlyList<int> expired;
        using (var conn = _dataSource.OpenConnection())
            expired = NormalizedStoreReader.ListExpiredHardDeletionIds(conn, account, now);

        bool purged = false;
        foreach (int characterId in expired)
        {
            if (TryHardDelete(account, characterId))
            {
                purged = true;
                FineageLogging.Write("accounts", "information", "character_purged",
                    ("account", account), ("character", characterId));
            }
            else
                FineageLogging.Write("accounts", "warning", "character_purge_refused",
                    ("account", account), ("character", characterId));
        }

        return purged;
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
    /// <returns><see langword="true"/> when ghosts were evicted or a concurrent row was hydrated during re-verify.</returns>
    bool ReconcileAccountInnerAgainstSql(string account, IReadOnlyList<CharacterRecord> sqlRows)
    {
        NormalizedStoreReader.AccountMetadataRow? meta;
        using (var conn = _dataSource.OpenConnection())
        {
            meta = NormalizedStoreReader.TryLoadAccountMetadata(conn, account);
            foreach (var row in sqlRows)
                HydrateIntoMemory(row, meta);
        }

        var liveIds = sqlRows.Select(r => r.Id).ToHashSet();
        IReadOnlyList<int> ghostCandidates = _inner.ListCharacterIdsForAccount(account)
            .Where(id => !liveIds.Contains(id))
            .ToList();
        if (ghostCandidates.Count == 0)
            return false;

        bool changed = false;
        using (EnterPersist())
        {
            using var verifyConn = _dataSource.OpenConnection();
            foreach (int characterId in ghostCandidates)
            {
                if (NormalizedStoreReader.TryLoadById(verifyConn, account, characterId) is { } live)
                {
                    HydrateIntoMemory(live, meta);
                    changed = true;
                    continue;
                }

                _inner.EvictCharacter(account, characterId);
                changed = true;
            }
        }

        return changed;
    }

    static bool IsUniqueNameViolation(PostgresException ex) =>
        ex.SqlState == PostgresErrorCodes.UniqueViolation
        && ex.ConstraintName?.Contains("name", StringComparison.OrdinalIgnoreCase) == true;
}
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// PostgreSQL-backed <see cref="IAccountStore"/>. In-process mutations reuse
/// <see cref="MemoryAccountStore"/>; clan/castle/manor/siegable state is mirrored into normalized SQL on every write
/// (<c>clans</c>, <c>clan_crests</c>, <c>clan_halls</c>, <c>castles</c>, <c>siege_clans</c>, manor tables,
/// <c>siegable_clan_halls</c>) so Zone boots without <c>store_snapshot</c>. Clans are authoritative in normalized SQL;
/// Login reads them with targeted queries, not the stale in-memory graph seeded from backup JSON.
/// </summary>
public sealed partial class PostgresAccountStore
{
    static readonly JsonSerializerOptions MirrorJson = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<ClanRecord> ListClans() => _inner.ListClans();

    public ClanRecord? FindClan(int clanId)
    {
        if (clanId <= 0)
            return null;
        if (_zoneRuntime)
            return _inner.FindClan(clanId);
        using var conn = OpenReadConnection();
        return NormalizedStoreReader.TryLoadClan(conn, clanId);
    }

    public ClanRecord? FindClanByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        if (_zoneRuntime)
            return _inner.FindClanByName(name);
        using var conn = OpenReadConnection();
        return NormalizedStoreReader.TryLoadClanByName(conn, name);
    }

    public ClanRecord? InsertClan(ClanRecord draft, CharacterClanState leader)
    {
        EnsureAccountCharactersHydratedFromSql(
            draft.Members.Select(m => (m.Account, m.CharacterId)));
        using (var conn = OpenReadConnection())
        {
            if (NormalizedStoreReader.TryLoadClanByName(conn, draft.Name) != null)
                return null;
        }

        var saved = _inner.InsertClan(draft, leader);
        if (saved == null)
            return null;
        try
        {
            MirrorInTransaction((conn, tx) =>
            {
                UpsertClanRow(conn, tx, saved);
                UpdateCharacterClan(conn, tx, leader with { ClanId = saved.Id });
            });
        }
        catch
        {
            _inner.RevertClanCreation(saved.Id, leader);
            throw;
        }

        return saved;
    }

    public bool UpdateClan(ClanRecord clan, IReadOnlyList<CharacterClanState> characters)
    {
        EnsureAccountCharactersHydratedFromSql(
            characters.Select(s => (s.Account, s.CharacterId)),
            logTiming: true);
        if (!_inner.UpdateClan(clan, characters))
            return false;
        Mirror(conn =>
        {
            UpsertClanRow(conn, null, clan);
            foreach (var state in characters)
                UpdateCharacterClan(conn, null, state);
        });
        return true;
    }

    public bool DeleteClan(int clanId, IReadOnlyList<CharacterClanState> characters)
    {
        EnsureAccountCharactersHydratedFromSql(
            characters.Select(s => (s.Account, s.CharacterId)),
            logTiming: true);
        if (!_inner.DeleteClan(clanId, characters))
            return false;
        Mirror(conn =>
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM clans WHERE id = @id";
                cmd.Parameters.AddWithValue("id", clanId);
                cmd.ExecuteNonQuery();
            }
            foreach (var state in characters)
                UpdateCharacterClan(conn, null, state);
        });
        return true;
    }

    public bool TrySetCharacterClanState(CharacterClanState state)
    {
        if (!EnsureAccountCharacterHydratedFromSql(state.Account, state.CharacterId, throwIfMissingSql: false))
            return false;
        if (!_inner.TrySetCharacterClanState(state))
            return false;
        Mirror(conn => UpdateCharacterClan(conn, null, state));
        return true;
    }

    public IReadOnlyList<CastleSave> ListCastles() => _inner.ListCastles();

    public IReadOnlyList<SiegeClanSave> ListSiegeClans() => _inner.ListSiegeClans();

    public bool SaveSiege(
        IReadOnlyList<CastleSave> castles,
        IReadOnlyList<SiegeClanSave> clans,
        IReadOnlyDictionary<int, int> clanCastleIds)
    {
        var previousCastles = _inner.ListCastles();
        var previousClans = _inner.ListSiegeClans();
        var previousCastleIds = _inner.ListClans().ToDictionary(c => c.Id, c => c.CastleId);
        if (!_inner.SaveSiege(castles, clans, clanCastleIds))
            return false;
        try
        {
            MirrorInTransaction((conn, tx) =>
            {
                NormalizedStoreWriter.ReplaceCastles(conn, tx, castles);
                NormalizedStoreWriter.ReplaceSiegeClans(conn, tx, clans);
                foreach (var clan in _inner.ListClans())
                    UpsertClanRow(conn, tx, clan);
            });
        }
        catch
        {
            _ = _inner.SaveSiege(previousCastles, previousClans, previousCastleIds);
            throw;
        }

        return true;
    }

    public IReadOnlyList<ManorProductionSave> ListManorProduction() => _inner.ListManorProduction();

    public IReadOnlyList<ManorProcureSave> ListManorProcure() => _inner.ListManorProcure();

    public bool SaveManor(IReadOnlyList<ManorProductionSave> production, IReadOnlyList<ManorProcureSave> procure)
    {
        if (!_inner.SaveManor(production, procure))
            return false;
        MirrorInTransaction((conn, tx) => NormalizedStoreWriter.ReplaceManor(conn, tx, production, procure));
        return true;
    }

    public CrestSave? InsertCrest(int kind, byte[] data)
    {
        var saved = _inner.InsertCrest(kind, data);
        if (saved != null)
            Mirror(conn =>
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    """
                    INSERT INTO clan_crests (id, kind, data, updated_at) VALUES (@id, @kind, @data, now())
                    ON CONFLICT (id) DO UPDATE SET kind = excluded.kind, data = excluded.data, updated_at = now()
                    """;
                cmd.Parameters.AddWithValue("id", saved.Id);
                cmd.Parameters.AddWithValue("kind", (short)saved.Kind);
                cmd.Parameters.AddWithValue("data", saved.Data);
                cmd.ExecuteNonQuery();
            });
        return saved;
    }

    public CrestSave? FindCrest(int crestId) => _inner.FindCrest(crestId);

    public IReadOnlyList<CrestSave> ListCrests() => _inner.ListCrests();

    public bool DeleteCrest(int crestId)
    {
        if (!_inner.DeleteCrest(crestId))
            return false;
        Mirror(conn =>
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM clan_crests WHERE id = @id";
            cmd.Parameters.AddWithValue("id", crestId);
            cmd.ExecuteNonQuery();
        });
        return true;
    }

    public IReadOnlyList<ClanHallSave> ListClanHalls() => _inner.ListClanHalls();

    public bool SaveClanHalls(IReadOnlyList<ClanHallSave> halls)
    {
        if (!_inner.SaveClanHalls(halls))
            return false;
        Mirror(conn =>
        {
            foreach (var hall in halls)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    """
                    INSERT INTO clan_halls (id, owner_clan_id, paid_until_unix_ms, auction_end_unix_ms, payload, updated_at)
                    VALUES (@id, @owner, @paid, @end, @payload::jsonb, now())
                    ON CONFLICT (id) DO UPDATE SET owner_clan_id = excluded.owner_clan_id,
                        paid_until_unix_ms = excluded.paid_until_unix_ms,
                        auction_end_unix_ms = excluded.auction_end_unix_ms,
                        payload = excluded.payload, updated_at = now()
                    """;
                cmd.Parameters.AddWithValue("id", hall.Id);
                cmd.Parameters.AddWithValue("owner", hall.OwnerClanId);
                cmd.Parameters.AddWithValue("paid", hall.PaidUntilUnixMs);
                cmd.Parameters.AddWithValue("end", hall.AuctionEndUnixMs);
                cmd.Parameters.AddWithValue("payload", JsonSerializer.Serialize(hall, MirrorJson));
                cmd.ExecuteNonQuery();
            }
        });
        return true;
    }

    public IReadOnlyList<SiegableClanHallSave> ListSiegableClanHalls() => _inner.ListSiegableClanHalls();

    public bool SaveSiegableClanHalls(IReadOnlyList<SiegableClanHallSave> halls)
    {
        if (!_inner.SaveSiegableClanHalls(halls))
            return false;
        MirrorInTransaction((conn, tx) => NormalizedStoreWriter.ReplaceSiegableClanHalls(conn, tx, halls));
        return true;
    }

    public bool TrySetCharacterTitle(string account, int characterId, AccountSessionFence fence, string title) =>
        RunSilent(
            () => _inner.TrySetCharacterTitle(account, characterId, fence, title),
            conn => NormalizedStoreWriter.UpdateCharacterTitle(conn, characterId, fence, title ?? ""));

    static void UpsertClanRow(NpgsqlConnection conn, NpgsqlTransaction? tx, ClanRecord clan)
    {
        if (PostgresPersistenceTestHooks.TestFailClanUpsert.Value)
            throw new InvalidOperationException("PostgresAccountStore test hook: simulated clan SQL upsert failure.");

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO clans (id, name, payload, updated_at) VALUES (@id, @name, @payload::jsonb, now())
            ON CONFLICT (id) DO UPDATE SET name = excluded.name, payload = excluded.payload, updated_at = now()
            """;
        cmd.Parameters.AddWithValue("id", clan.Id);
        cmd.Parameters.AddWithValue("name", clan.Name);
        cmd.Parameters.AddWithValue("payload", JsonSerializer.Serialize(clan, MirrorJson));
        cmd.ExecuteNonQuery();
    }

    static void UpdateCharacterClan(NpgsqlConnection conn, NpgsqlTransaction? tx, CharacterClanState state)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            UPDATE characters
            SET clan_id = @clan, clan_join_expiry_unix_ms = @join, clan_create_expiry_unix_ms = @create, updated_at = now()
            WHERE id = @id
            """;
        cmd.Parameters.AddWithValue("id", state.CharacterId);
        cmd.Parameters.AddWithValue("clan", state.ClanId);
        cmd.Parameters.AddWithValue("join", state.JoinExpiryUnixMs);
        cmd.Parameters.AddWithValue("create", state.CreateExpiryUnixMs);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Loads normalized SQL characters into <see cref="MemoryAccountStore"/> when zone memory is empty after a fresh boot.
    /// Public <see cref="FindById"/> always calls <see cref="HydrateIntoMemory"/>; this verifies the mirror actually holds the row.
    /// </summary>
    bool EnsureAccountCharacterHydratedFromSql(string account, int characterId, bool throwIfMissingSql)
    {
        if (_inner.FindById(account, characterId) != null)
            return true;
        CharacterRecord? record = FindById(account, characterId);
        if (record == null)
        {
            if (throwIfMissingSql)
                throw new InvalidOperationException(
                    $"clan operation character {characterId} for account {account} is missing from normalized SQL");
            return false;
        }

        if (_inner.FindById(account, characterId) == null)
            throw new InvalidOperationException(
                $"clan operation character {characterId} for account {account} did not hydrate into zone memory after SQL load");
        return true;
    }

    void EnsureAccountCharactersHydratedFromSql(
        IEnumerable<(string Account, int CharacterId)> characters,
        bool logTiming = false)
    {
        ArgumentNullException.ThrowIfNull(characters);
        var refs = characters as IReadOnlyList<(string Account, int CharacterId)> ?? characters.ToList();
        if (refs.Count == 0)
            return;

        if (logTiming && refs.Count >= 40)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                foreach (var (account, characterId) in refs)
                    EnsureAccountCharacterHydratedFromSql(account, characterId, throwIfMissingSql: true);
            }
            finally
            {
                sw.Stop();
                FineageLogging.Write(
                    "accounts",
                    "information",
                    "clan_hydrate_bulk",
                    ("count", refs.Count),
                    ("elapsed_ms", sw.ElapsedMilliseconds));
            }

            return;
        }

        foreach (var (account, characterId) in refs)
            EnsureAccountCharacterHydratedFromSql(account, characterId, throwIfMissingSql: true);
    }

    /// <summary>Atomic SQL mirror for castle/siege/manor writes; rolls back the whole replace on any failure.</summary>
    void MirrorInTransaction(Action<NpgsqlConnection, NpgsqlTransaction> sql, [CallerMemberName] string operation = "")
    {
        using (EnterPersist())
        {
            using var conn = OpenPgConnection(operation);
            using var tx = conn.BeginTransaction();
            try
            {
                sql(conn, tx);
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }
    }

    void Mirror(Action<NpgsqlConnection> sql, [CallerMemberName] string operation = "")
    {
        using (EnterPersist())
        {
            using var conn = OpenPgConnection(operation);
            sql(conn);
        }
    }
}
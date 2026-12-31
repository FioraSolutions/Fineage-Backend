using Fineage.Game.Punishment;
using Npgsql;
using NpgsqlTypes;

namespace Fineage.Accounts;

static partial class NormalizedStoreWriter
{
    public static AccountSessionLeaseAcquireStatus TryAcquireAccountSessionLease(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        int characterId,
        string zoneId,
        Guid sessionId,
        AccountSessionLeaseCaptureMode mode,
        long nowUnixMs,
        out AccountSessionFence fence)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(tx);
        string loginAccount = AccountLoginNames.Require(account);
        string validZone = ZoneTicketIds.Require(zoneId);
        if (sessionId == Guid.Empty)
            throw new ArgumentException("session id is required", nameof(sessionId));

        long generation;
        using (var select = conn.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText =
                """
                SELECT character_id, zone_id, session_id, generation, heartbeat_ms
                FROM account_session_leases
                WHERE lower(account_id) = lower(@account)
                FOR UPDATE
                """;
            select.Parameters.AddWithValue("account", loginAccount);
            using var reader = select.ExecuteReader();
            if (!reader.Read())
            {
                reader.Close();
                generation = 1;
                InsertAccountSessionLease(
                    conn, tx, loginAccount, characterId, validZone, sessionId, generation, nowUnixMs);
                MirrorCharacterSessionFence(conn, tx, characterId, loginAccount, validZone, sessionId, generation, nowUnixMs);
                fence = new AccountSessionFence(sessionId, generation);
                return AccountSessionLeaseAcquireStatus.Acquired;
            }

            int heldCharacter = reader.GetInt32(0);
            string heldZone = reader.GetString(1);
            Guid heldSession = reader.GetGuid(2);
            long heldGeneration = reader.GetInt64(3);
            long heartbeatMs = reader.GetInt64(4);
            reader.Close();

            bool fresh = nowUnixMs - heartbeatMs < CharacterSessionLease.LengthMs;
            if (fresh && heldSession != sessionId && mode == AccountSessionLeaseCaptureMode.Exclusive)
            {
                fence = default;
                return AccountSessionLeaseAcquireStatus.HeldByOtherSession;
            }

            if (fresh
                && mode == AccountSessionLeaseCaptureMode.HandoffTicket
                && !string.Equals(heldZone, validZone, StringComparison.Ordinal))
            {
                fence = default;
                return AccountSessionLeaseAcquireStatus.HeldByOtherZone;
            }

            generation = heldGeneration + 1;
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText =
                """
                UPDATE account_session_leases
                SET character_id = @character_id,
                    zone_id = @zone_id,
                    session_id = @session_id,
                    generation = @generation,
                    heartbeat_ms = @heartbeat_ms
                WHERE lower(account_id) = lower(@account)
                """;
            update.Parameters.AddWithValue("account", loginAccount);
            update.Parameters.AddWithValue("character_id", characterId);
            update.Parameters.AddWithValue("zone_id", validZone);
            update.Parameters.AddWithValue("session_id", sessionId);
            update.Parameters.AddWithValue("generation", generation);
            update.Parameters.AddWithValue("heartbeat_ms", nowUnixMs);
            if (update.ExecuteNonQuery() != 1)
                throw new InvalidOperationException($"account session lease update failed for account {loginAccount}");

            if (heldCharacter != characterId)
            {
                using var clear = conn.CreateCommand();
                clear.Transaction = tx;
                clear.CommandText =
                    """
                    UPDATE characters
                    SET session_id = NULL, session_generation = 0
                    WHERE id = @id AND lower(account) = lower(@account)
                    """;
                clear.Parameters.AddWithValue("id", heldCharacter);
                clear.Parameters.AddWithValue("account", loginAccount);
                clear.ExecuteNonQuery();
            }

            MirrorCharacterSessionFence(conn, tx, characterId, loginAccount, validZone, sessionId, generation, nowUnixMs);
            fence = new AccountSessionFence(sessionId, generation);
            return AccountSessionLeaseAcquireStatus.Acquired;
        }
    }

    static void InsertAccountSessionLease(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        int characterId,
        string zoneId,
        Guid sessionId,
        long generation,
        long heartbeatMs)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO account_session_leases (account_id, character_id, zone_id, session_id, generation, heartbeat_ms)
            VALUES (@account, @character_id, @zone_id, @session_id, @generation, @heartbeat_ms)
            """;
        cmd.Parameters.AddWithValue("account", account);
        cmd.Parameters.AddWithValue("character_id", characterId);
        cmd.Parameters.AddWithValue("zone_id", zoneId);
        cmd.Parameters.AddWithValue("session_id", sessionId);
        cmd.Parameters.AddWithValue("generation", generation);
        cmd.Parameters.AddWithValue("heartbeat_ms", heartbeatMs);
        cmd.ExecuteNonQuery();
    }

    static void MirrorCharacterSessionFence(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        int characterId,
        string account,
        string zoneId,
        Guid sessionId,
        long generation,
        long heartbeatMs)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            UPDATE characters
            SET session_id = @session_id,
                session_generation = @generation,
                session_owner = @zone_id,
                session_heartbeat_ms = @heartbeat_ms
            WHERE id = @id AND lower(account) = lower(@account)
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("account", account);
        cmd.Parameters.AddWithValue("session_id", sessionId);
        cmd.Parameters.AddWithValue("generation", generation);
        cmd.Parameters.AddWithValue("zone_id", zoneId);
        cmd.Parameters.AddWithValue("heartbeat_ms", heartbeatMs);
        if (cmd.ExecuteNonQuery() != 1)
            throw new InvalidOperationException(
                $"character session fence mirror failed for character {characterId} account {account}");
    }

    /// <summary>
    /// Extends heartbeats for every lease whose account/session/generation exactly matches a captured fence (#1576).
    /// One round-trip inside the economy commit transaction; players whose inventory is unchanged do not appear here.
    /// </summary>
    public static int RefreshAccountSessionLeasesBatch(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        IReadOnlyList<(string Account, int CharacterId, AccountSessionFence Fence)> leases) =>
        RefreshAccountSessionLeasesBatchReturning(conn, tx, leases).Count;

    /// <summary>
    /// Extends only <c>account_session_leases</c> heartbeats. Character rows are updated separately (#1586 Batch 47 deadlock).
    /// </summary>
    public static HashSet<(string Account, AccountSessionFence Fence)> RefreshAccountSessionLeasesBatchReturning(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        IReadOnlyList<(string Account, int CharacterId, AccountSessionFence Fence)> leases,
        Dictionary<(string Account, AccountSessionFence Fence), string>? refreshedZones = null)
    {
        var refreshed = new HashSet<(string Account, AccountSessionFence Fence)>();
        if (leases.Count == 0)
            return refreshed;

        var ordered = new List<(string Account, int CharacterId, AccountSessionFence Fence)>(leases.Count);
        foreach (var row in leases)
        {
            if (row.Fence.IsValid)
                ordered.Add(row);
        }

        if (ordered.Count == 0)
            return refreshed;
        ordered.Sort(static (a, b) => a.CharacterId.CompareTo(b.CharacterId));

        for (int offset = 0; offset < ordered.Count; offset += CharacterSessionLease.RefreshLockBatchSize)
        {
            int count = Math.Min(CharacterSessionLease.RefreshLockBatchSize, ordered.Count - offset);
            var accounts = new string[count];
            var sessionIds = new Guid[count];
            var generations = new long[count];
            var characterIds = new int[count];
            for (int i = 0; i < count; i++)
            {
                var row = ordered[offset + i];
                accounts[i] = AccountLoginNames.Require(row.Account);
                sessionIds[i] = row.Fence.SessionId;
                generations[i] = row.Fence.Generation;
                characterIds[i] = row.CharacterId;
            }

            using (var lockCmd = conn.CreateCommand())
            {
                lockCmd.Transaction = tx;
                lockCmd.CommandText =
                    """
                    WITH wanted AS (
                      SELECT * FROM unnest(@accounts::text[], @session_ids::uuid[], @generations::bigint[], @character_ids::int[])
                        AS t(account_id, session_id, generation, character_id)
                    )
                    SELECT l.account_id
                    FROM account_session_leases l
                    INNER JOIN wanted w
                      ON lower(l.account_id) = lower(w.account_id)
                     AND l.session_id = w.session_id
                     AND l.generation = w.generation
                    ORDER BY l.character_id
                    FOR UPDATE OF l
                    """;
                lockCmd.Parameters.AddWithValue("accounts", accounts);
                lockCmd.Parameters.AddWithValue("session_ids", sessionIds);
                lockCmd.Parameters.AddWithValue("generations", generations);
                lockCmd.Parameters.AddWithValue("character_ids", characterIds);
                lockCmd.ExecuteNonQuery();
            }

            var returnedAccounts = new List<string>();
            var returnedSessions = new List<Guid>();
            var returnedGenerations = new List<long>();
            var returnedZones = new List<string>();

            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                WITH wanted AS (
                  SELECT * FROM unnest(@accounts::text[], @session_ids::uuid[], @generations::bigint[], @character_ids::int[])
                    AS t(account_id, session_id, generation, character_id)
                )
                UPDATE account_session_leases l
                SET heartbeat_ms = floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint
                FROM wanted w
                WHERE lower(l.account_id) = lower(w.account_id)
                  AND l.session_id = w.session_id
                  AND l.generation = w.generation
                RETURNING lower(l.account_id), l.session_id, l.generation, l.zone_id
                """;
            cmd.Parameters.AddWithValue("accounts", accounts);
            cmd.Parameters.AddWithValue("session_ids", sessionIds);
            cmd.Parameters.AddWithValue("generations", generations);
            cmd.Parameters.AddWithValue("character_ids", characterIds);
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    returnedAccounts.Add(reader.GetString(0));
                    returnedSessions.Add(reader.GetGuid(1));
                    returnedGenerations.Add(reader.GetInt64(2));
                    returnedZones.Add(reader.GetString(3));
                }
            }

            for (int i = 0; i < count; i++)
            {
                var row = ordered[offset + i];
                var fence = row.Fence;
                string loginAccount = accounts[i];
                for (int j = 0; j < returnedAccounts.Count; j++)
                {
                    if (!string.Equals(returnedAccounts[j], loginAccount, StringComparison.OrdinalIgnoreCase)
                        || returnedSessions[j] != fence.SessionId
                        || returnedGenerations[j] != fence.Generation)
                        continue;
                    refreshed.Add((row.Account, fence));
                    if (refreshedZones != null)
                        refreshedZones[(row.Account, fence)] = returnedZones[j];
                    break;
                }
            }
        }

        return refreshed;
    }

    /// <summary>
    /// Bumps <c>characters.session_heartbeat_ms</c> for refreshed leases in a transaction that touches only characters (#1586).
    /// </summary>
    public static void RefreshCharacterSessionHeartbeats(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        IReadOnlyList<(int CharacterId, string Account, AccountSessionFence Fence)> refreshed)
    {
        if (refreshed.Count == 0)
            return;

        var ordered = new List<(int CharacterId, string Account, AccountSessionFence Fence)>(refreshed.Count);
        foreach (var row in refreshed)
        {
            if (row.Fence.IsValid)
                ordered.Add(row);
        }

        if (ordered.Count == 0)
            return;
        ordered.Sort(static (a, b) => a.CharacterId.CompareTo(b.CharacterId));

        long heartbeatMs = ReadDatabaseUnixMs(conn, tx);
        for (int offset = 0; offset < ordered.Count; offset += CharacterSessionLease.RefreshLockBatchSize)
        {
            int count = Math.Min(CharacterSessionLease.RefreshLockBatchSize, ordered.Count - offset);
            var characterIds = new int[count];
            var accounts = new string[count];
            var sessionIds = new Guid[count];
            var generations = new long[count];
            for (int i = 0; i < count; i++)
            {
                var row = ordered[offset + i];
                characterIds[i] = row.CharacterId;
                accounts[i] = AccountLoginNames.Require(row.Account);
                sessionIds[i] = row.Fence.SessionId;
                generations[i] = row.Fence.Generation;
            }

            using (var lockCmd = conn.CreateCommand())
            {
                lockCmd.Transaction = tx;
                lockCmd.CommandText =
                    """
                    SELECT c.id
                    FROM characters c
                    WHERE c.id = ANY(@character_ids)
                    ORDER BY c.id
                    FOR UPDATE
                    """;
                lockCmd.Parameters.AddWithValue("character_ids", characterIds);
                lockCmd.ExecuteNonQuery();
            }

            using var character = conn.CreateCommand();
            character.Transaction = tx;
            character.CommandText =
                """
                WITH refreshed AS (
                  SELECT * FROM unnest(@accounts::text[], @session_ids::uuid[], @generations::bigint[])
                    AS t(account_id, session_id, generation)
                )
                UPDATE characters c
                SET session_heartbeat_ms = @heartbeat_ms
                FROM refreshed r
                WHERE lower(c.account) = r.account_id
                  AND c.session_id = r.session_id
                  AND c.session_generation = r.generation
                  AND c.id = ANY(@character_ids)
                """;
            character.Parameters.AddWithValue("accounts", accounts);
            character.Parameters.AddWithValue("session_ids", sessionIds);
            character.Parameters.AddWithValue("generations", generations);
            character.Parameters.AddWithValue("character_ids", characterIds);
            character.Parameters.AddWithValue("heartbeat_ms", heartbeatMs);
            _ = character.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Locks and verifies the account lease row, then bumps the heartbeat. Caller updates the in-memory mirror after
    /// commit (#1586 enter gate).
    /// </summary>
    public static bool TryConfirmAccountSessionLeaseAtEnter(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        int characterId,
        AccountSessionFence fence,
        long nowUnixMs,
        out string zoneId)
    {
        zoneId = "";
        if (!fence.IsValid)
            return false;
        string loginAccount = AccountLoginNames.Require(account);
        if (!TryBeginCharacterWrite(conn, tx, characterId, fence))
            return false;

        using var select = conn.CreateCommand();
        select.Transaction = tx;
        select.CommandText =
            """
            SELECT character_id, zone_id, session_id, generation
            FROM account_session_leases
            WHERE lower(account_id) = lower(@account)
            FOR UPDATE
            """;
        select.Parameters.AddWithValue("account", loginAccount);
        using var reader = select.ExecuteReader();
        if (!reader.Read())
        {
            reader.Close();
            return false;
        }

        int heldCharacter = reader.GetInt32(0);
        string heldZone = reader.GetString(1);
        Guid heldSession = reader.GetGuid(2);
        long heldGeneration = reader.GetInt64(3);
        reader.Close();
        if (heldCharacter != characterId
            || heldSession != fence.SessionId
            || heldGeneration != fence.Generation)
            return false;

        using var update = conn.CreateCommand();
        update.Transaction = tx;
        update.CommandText =
            """
            UPDATE account_session_leases
            SET heartbeat_ms = @heartbeat_ms
            WHERE lower(account_id) = lower(@account)
              AND session_id = @session_id
              AND generation = @generation
            """;
        update.Parameters.AddWithValue("account", loginAccount);
        update.Parameters.AddWithValue("session_id", fence.SessionId);
        update.Parameters.AddWithValue("generation", fence.Generation);
        update.Parameters.AddWithValue("heartbeat_ms", nowUnixMs);
        if (update.ExecuteNonQuery() != 1)
            return false;

        MirrorCharacterSessionFence(
            conn, tx, characterId, loginAccount, heldZone, fence.SessionId, fence.Generation, nowUnixMs);
        zoneId = heldZone;
        return true;
    }

    public static bool TryRefreshAccountSessionLease(
        NpgsqlConnection conn,
        string account,
        AccountSessionFence fence)
    {
        if (!fence.IsValid)
            return false;
        string loginAccount = AccountLoginNames.Require(account);
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            UPDATE account_session_leases
            SET heartbeat_ms = floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint
            WHERE lower(account_id) = lower(@account)
              AND session_id = @session_id
              AND generation = @generation
            """;
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("session_id", fence.SessionId);
        cmd.Parameters.AddWithValue("generation", fence.Generation);
        if (cmd.ExecuteNonQuery() != 1)
            return false;

        using var character = conn.CreateCommand();
        character.CommandText =
            """
            UPDATE characters
            SET session_heartbeat_ms = floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint
            WHERE lower(account) = lower(@account)
              AND session_id = @session_id
              AND session_generation = @generation
            """;
        character.Parameters.AddWithValue("account", loginAccount);
        character.Parameters.AddWithValue("session_id", fence.SessionId);
        character.Parameters.AddWithValue("generation", fence.Generation);
        return character.ExecuteNonQuery() == 1;
    }

    public static bool TryReleaseAccountSessionLease(
        NpgsqlConnection conn,
        string account,
        int characterId,
        AccountSessionFence fence)
    {
        if (!fence.IsValid)
            return false;
        string loginAccount = AccountLoginNames.Require(account);
        using var tx = conn.BeginTransaction();

        using (var lease = conn.CreateCommand())
        {
            lease.Transaction = tx;
            lease.CommandText =
                """
                DELETE FROM account_session_leases
                WHERE lower(account_id) = lower(@account)
                  AND session_id = @session_id
                  AND generation = @generation
                """;
            lease.Parameters.AddWithValue("account", loginAccount);
            lease.Parameters.AddWithValue("session_id", fence.SessionId);
            lease.Parameters.AddWithValue("generation", fence.Generation);
            if (lease.ExecuteNonQuery() != 1)
                return false;
        }

        using (var character = conn.CreateCommand())
        {
            character.Transaction = tx;
            character.CommandText =
                """
                UPDATE characters
                SET session_id = NULL,
                    session_generation = 0,
                    session_owner = NULL,
                    session_heartbeat_ms = 0
                WHERE id = @id
                  AND lower(account) = lower(@account)
                  AND session_id = @session_id
                  AND session_generation = @generation
                """;
            character.Parameters.AddWithValue("id", characterId);
            character.Parameters.AddWithValue("account", loginAccount);
            character.Parameters.AddWithValue("session_id", fence.SessionId);
            character.Parameters.AddWithValue("generation", fence.Generation);
            if (character.ExecuteNonQuery() != 1)
                return false;
        }

        tx.Commit();
        return true;
    }

    public static int ReleaseAccountSessionLeasesForZones(NpgsqlConnection conn, IReadOnlyList<string> zoneIds)
    {
        ArgumentNullException.ThrowIfNull(zoneIds);
        if (zoneIds.Count == 0)
            return 0;

        using var tx = conn.BeginTransaction();
        using var cleared = conn.CreateCommand();
        cleared.Transaction = tx;
        cleared.CommandText =
            """
            UPDATE characters c
            SET session_id = NULL,
                session_generation = 0,
                session_owner = NULL,
                session_heartbeat_ms = 0
            FROM account_session_leases l
            WHERE lower(c.account) = lower(l.account_id)
              AND c.session_id = l.session_id
              AND c.session_generation = l.generation
              AND l.zone_id = ANY(@zones)
            """;
        cleared.Parameters.AddWithValue("zones", zoneIds.ToArray());
        cleared.ExecuteNonQuery();

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM account_session_leases WHERE zone_id = ANY(@zones)";
        cmd.Parameters.AddWithValue("zones", zoneIds.ToArray());
        int released = cmd.ExecuteNonQuery();
        tx.Commit();
        return released;
    }

    public static bool IsCharacterInSession(NpgsqlConnection conn, NpgsqlTransaction? tx, int characterId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            SELECT l.heartbeat_ms,
                   floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint - l.heartbeat_ms < @lease
            FROM account_session_leases l
            INNER JOIN characters c ON c.id = @id AND lower(c.account) = lower(l.account_id)
            WHERE l.character_id = @id
            FOR UPDATE OF l
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        cmd.Parameters.AddWithValue("lease", CharacterSessionLease.LengthMs);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return false;
        return reader.GetBoolean(1);
    }

    public static string CharacterFenceSql =>
        " AND session_id = @session_id AND session_generation = @session_generation";

    /// <summary>Locks the character row when the fence is valid; only verifies existence when it is not.</summary>
    public static bool TryBeginCharacterWrite(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        int characterId,
        AccountSessionFence fence)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("id", characterId);
        if (fence.IsValid)
        {
            cmd.CommandText = $"SELECT 1 FROM characters WHERE id = @id{CharacterFenceSql} FOR UPDATE";
            AddFenceParameters(cmd, fence);
        }
        else
            cmd.CommandText = "SELECT 1 FROM characters WHERE id = @id FOR UPDATE";

        using var reader = cmd.ExecuteReader();
        return reader.Read();
    }

    public static string OptionalCharacterFenceSql(AccountSessionFence fence) =>
        fence.IsValid ? CharacterFenceSql : "";

    public static void AddFenceParameters(NpgsqlCommand cmd, AccountSessionFence fence)
    {
        cmd.Parameters.AddWithValue("session_id", fence.SessionId);
        cmd.Parameters.Add(new NpgsqlParameter("session_generation", NpgsqlDbType.Bigint) { Value = fence.Generation });
    }
}
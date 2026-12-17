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
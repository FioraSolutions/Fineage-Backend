using Fineage.Game.Punishment;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreWriter
{
    const int ZoneTicketPruneBatch = 128;

    public static void SeedPunishmentRowIfMissing(NpgsqlConnection conn)
    {
        WorldStateDocument document = WorldStatePunishments.EmptyDocument(revision: 1);
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO world_state (system, schema_version, revision, payload)
            VALUES (@system, @version, @revision, @payload::jsonb)
            ON CONFLICT (system) DO NOTHING
            """;
        cmd.Parameters.AddWithValue("system", document.System);
        cmd.Parameters.AddWithValue("version", document.SchemaVersion);
        cmd.Parameters.AddWithValue("revision", document.Revision);
        cmd.Parameters.Add(new NpgsqlParameter("payload", NpgsqlTypes.NpgsqlDbType.Jsonb) { Value = document.Json });
        cmd.ExecuteNonQuery();
    }

    /// <summary>Inserts a ticket; expiry is computed in the database clock.</summary>
    public static long IssueZoneTicket(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        byte[] tokenHash,
        string account,
        int characterId,
        string zoneId)
    {
        string loginAccount = AccountLoginNames.Require(account);
        string validZoneId = ZoneTicketIds.Require(zoneId);
        using var prune = conn.CreateCommand();
        prune.Transaction = tx;
        prune.CommandText =
            """
            DELETE FROM zone_tickets
            WHERE token_hash IN (
                SELECT token_hash FROM zone_tickets
                WHERE expires_at < clock_timestamp() - interval '1 hour'
                LIMIT @batch
            )
            """;
        prune.Parameters.AddWithValue("batch", ZoneTicketPruneBatch);
        prune.ExecuteNonQuery();

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO zone_tickets (token_hash, account_id, character_id, zone_id, issued_at, expires_at)
            VALUES (
                @hash,
                @account,
                @character_id,
                @zone_id,
                clock_timestamp(),
                clock_timestamp() + interval '30 seconds')
            RETURNING floor(extract(epoch FROM expires_at))::bigint
            """;
        cmd.Parameters.AddWithValue("hash", tokenHash);
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("character_id", characterId);
        cmd.Parameters.AddWithValue("zone_id", validZoneId);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public static ZoneTicketConsumeStatus TryConsumeZoneTicket(
        NpgsqlConnection conn,
        byte[] tokenHash,
        string account,
        string zoneId,
        out ConsumedZoneTicket? consumed)
    {
        consumed = null;
        if (!AccountLoginNames.TryNormalizeWire(account, out string loginAccount))
            return ZoneTicketConsumeStatus.Invalid;

        string validZoneId = ZoneTicketIds.Require(zoneId);
        using var tx = conn.BeginTransaction();
        long nowUnixMs = ReadDatabaseUnixMs(conn, tx);

        string? outcome = null;
        string rowAccount = "";
        int characterId = 0;
        string characterName = "";
        int classId = 0;
        int race = 0;
        int sex = 0;
        long expiresUnix = 0;

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                SELECT outcome,
                       account_id,
                       character_id,
                       character_name,
                       class_id,
                       race,
                       sex,
                       expires_unix
                FROM fineage_consume_zone_ticket(@hash, @account, @zone_id)
                """;
            cmd.Parameters.AddWithValue("hash", tokenHash);
            cmd.Parameters.AddWithValue("account", loginAccount);
            cmd.Parameters.AddWithValue("zone_id", validZoneId);
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                outcome = reader.GetString(0);
                if (outcome == "ok")
                {
                    rowAccount = reader.GetString(1);
                    characterId = reader.GetInt32(2);
                    characterName = reader.GetString(3);
                    classId = reader.GetInt32(4);
                    race = reader.GetInt32(5);
                    sex = reader.GetInt32(6);
                    expiresUnix = reader.GetInt64(7);
                }
            }
        }

        if (outcome == null)
        {
            tx.Rollback();
            return ZoneTicketConsumeStatus.Invalid;
        }

        if (outcome == "invalid")
        {
            tx.Rollback();
            return ZoneTicketConsumeStatus.Invalid;
        }

        if (outcome == "expired")
        {
            tx.Rollback();
            return ZoneTicketConsumeStatus.Expired;
        }

        if (outcome == "account_banned")
        {
            tx.Rollback();
            return ZoneTicketConsumeStatus.AccountBanned;
        }

        if (outcome != "ok")
        {
            tx.Rollback();
            throw new InvalidOperationException($"fineage_consume_zone_ticket returned unknown outcome '{outcome}'");
        }

        Guid sessionId = Guid.NewGuid();
        var acquire = TryAcquireAccountSessionLease(
            conn,
            tx,
            loginAccount,
            characterId,
            validZoneId,
            sessionId,
            AccountSessionLeaseCaptureMode.HandoffTicket,
            nowUnixMs,
            out AccountSessionFence fence);
        if (acquire == AccountSessionLeaseAcquireStatus.HeldByOtherZone)
        {
            tx.Rollback();
            return ZoneTicketConsumeStatus.SessionLeaseDenied;
        }

        if (acquire != AccountSessionLeaseAcquireStatus.Acquired)
        {
            tx.Rollback();
            return ZoneTicketConsumeStatus.SessionLeaseDenied;
        }

        tx.Commit();
        consumed = new ConsumedZoneTicket(
            rowAccount,
            characterId,
            characterName,
            classId,
            race,
            sex,
            expiresUnix,
            fence);
        return ZoneTicketConsumeStatus.Ok;
    }

    public static long ReadDatabaseUnixMs(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "SELECT floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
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

        int ticketCharacterId;
        using (var select = conn.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText =
                """
                SELECT account_id, character_id, zone_id, consumed_at IS NOT NULL, expires_at > clock_timestamp()
                FROM zone_tickets
                WHERE token_hash = @hash
                FOR UPDATE
                """;
            select.Parameters.AddWithValue("hash", tokenHash);
            using var reader = select.ExecuteReader();
            if (!reader.Read())
                return ZoneTicketConsumeStatus.Invalid;

            string rowAccount = reader.GetString(0);
            ticketCharacterId = reader.GetInt32(1);
            string rowZone = reader.GetString(2);
            bool alreadyConsumed = reader.GetBoolean(3);
            bool isLive = reader.GetBoolean(4);
            reader.Close();

            if (alreadyConsumed)
                return ZoneTicketConsumeStatus.Invalid;

            if (!AccountLoginNames.EqualsNormalized(rowAccount, loginAccount) || rowZone != validZoneId)
                return ZoneTicketConsumeStatus.Invalid;

            if (!isLive)
                return ZoneTicketConsumeStatus.Expired;
        }

        string characterName;
        int classId;
        int race;
        int sex;
        using (var character = conn.CreateCommand())
        {
            character.Transaction = tx;
            character.CommandText =
                """
                SELECT name, class_id, race, sex FROM characters
                WHERE id = @id AND lower(account) = lower(@account)
                  AND delete_at IS NULL
                """;
            character.Parameters.AddWithValue("id", ticketCharacterId);
            character.Parameters.AddWithValue("account", loginAccount);
            using var reader = character.ExecuteReader();
            if (!reader.Read())
                return ZoneTicketConsumeStatus.Invalid;
            characterName = reader.GetString(0);
            classId = reader.GetInt32(1);
            race = reader.GetInt32(2);
            sex = reader.GetInt32(3);
            reader.Close();
        }

        PunishmentSnapshot punishments = ReadPunishmentSnapshotRequired(conn, tx);
        long nowUnixMs = ReadDatabaseUnixMs(conn, tx);
        if (AccountLoginBanRules.IsBanned(punishments, loginAccount, nowUnixMs, out _))
            return ZoneTicketConsumeStatus.AccountBanned;

        Guid sessionId = Guid.NewGuid();
        var acquire = TryAcquireAccountSessionLease(
            conn,
            tx,
            loginAccount,
            ticketCharacterId,
            validZoneId,
            sessionId,
            AccountSessionLeaseCaptureMode.HandoffTicket,
            nowUnixMs,
            out AccountSessionFence fence);
        if (acquire == AccountSessionLeaseAcquireStatus.HeldByOtherZone)
            return ZoneTicketConsumeStatus.SessionLeaseDenied;
        if (acquire != AccountSessionLeaseAcquireStatus.Acquired)
            return ZoneTicketConsumeStatus.SessionLeaseDenied;

        long expiresUnix;
        using (var consume = conn.CreateCommand())
        {
            consume.Transaction = tx;
            consume.CommandText =
                """
                UPDATE zone_tickets
                SET consumed_at = clock_timestamp()
                WHERE token_hash = @hash
                  AND lower(account_id) = lower(@account)
                  AND zone_id = @zone_id
                  AND consumed_at IS NULL
                  AND expires_at > clock_timestamp()
                RETURNING floor(extract(epoch FROM expires_at))::bigint
                """;
            consume.Parameters.AddWithValue("hash", tokenHash);
            consume.Parameters.AddWithValue("account", loginAccount);
            consume.Parameters.AddWithValue("zone_id", validZoneId);
            object? exp = consume.ExecuteScalar();
            if (exp == null)
                return ZoneTicketConsumeStatus.Invalid;

            expiresUnix = Convert.ToInt64(exp);
        }

        tx.Commit();
        consumed = new ConsumedZoneTicket(
            loginAccount,
            ticketCharacterId,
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

    static PunishmentSnapshot ReadPunishmentSnapshotRequired(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            SELECT schema_version, payload::text
            FROM world_state
            WHERE system = @system
            """;
        cmd.Parameters.AddWithValue("system", PunishmentStateJson.System);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            reader.Close();
            throw new InvalidOperationException(
                $"punishment state is missing: no world_state row for system='{PunishmentStateJson.System}' in zone ticket consume");
        }

        int schemaVersion = reader.GetInt32(0);
        string json = reader.GetString(1);
        reader.Close();
        string where = $"database world_state system='{PunishmentStateJson.System}' in zone ticket consume";
        return WorldStatePunishments.ParsePunishmentDocument(schemaVersion, json, where)!;
    }
}
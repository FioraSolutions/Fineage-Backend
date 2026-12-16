using Fineage.Game.Punishment;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreWriter
{
    const int ZoneTicketPruneBatch = 128;

    public static void IssueZoneTicket(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        byte[] tokenHash,
        string account,
        int characterId,
        string zoneId,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt)
    {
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
            VALUES (@hash, @account, @character_id, @zone_id, @issued, @expires)
            """;
        cmd.Parameters.AddWithValue("hash", tokenHash);
        cmd.Parameters.AddWithValue("account", account.Trim());
        cmd.Parameters.AddWithValue("character_id", characterId);
        cmd.Parameters.AddWithValue("zone_id", zoneId);
        cmd.Parameters.AddWithValue("issued", issuedAt);
        cmd.Parameters.AddWithValue("expires", expiresAt);
        cmd.ExecuteNonQuery();
    }

    public static ZoneTicketConsumeStatus TryConsumeZoneTicket(
        NpgsqlConnection conn,
        byte[] tokenHash,
        string account,
        string zoneId,
        out ConsumedZoneTicket? consumed)
    {
        consumed = null;
        using var tx = conn.BeginTransaction();
        try
        {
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
                {
                    tx.Rollback();
                    return ZoneTicketConsumeStatus.Invalid;
                }

                string rowAccount = reader.GetString(0);
                ticketCharacterId = reader.GetInt32(1);
                string rowZone = reader.GetString(2);
                bool alreadyConsumed = reader.GetBoolean(3);
                bool isLive = reader.GetBoolean(4);
                reader.Close();

                if (alreadyConsumed)
                {
                    tx.Rollback();
                    return ZoneTicketConsumeStatus.Invalid;
                }

                if (!string.Equals(rowAccount, account, StringComparison.OrdinalIgnoreCase) || rowZone != zoneId)
                {
                    tx.Rollback();
                    return ZoneTicketConsumeStatus.Invalid;
                }

                if (!isLive)
                {
                    tx.Rollback();
                    return ZoneTicketConsumeStatus.Expired;
                }
            }

            using (var character = conn.CreateCommand())
            {
                character.Transaction = tx;
                character.CommandText =
                    """
                    SELECT 1 FROM characters
                    WHERE id = @id AND lower(account) = lower(@account)
                      AND delete_at IS NULL
                    """;
                character.Parameters.AddWithValue("id", ticketCharacterId);
                character.Parameters.AddWithValue("account", account.Trim());
                if (character.ExecuteScalar() == null)
                {
                    tx.Rollback();
                    return ZoneTicketConsumeStatus.Invalid;
                }
            }

            PunishmentSnapshot? punishments = ReadPunishmentSnapshot(conn, tx);
            long nowUnixMs = ReadDatabaseUnixMs(conn, tx);
            if (AccountLoginBanRules.IsBanned(punishments, account, nowUnixMs, out _))
            {
                tx.Rollback();
                return ZoneTicketConsumeStatus.AccountBanned;
            }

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
                consume.Parameters.AddWithValue("account", account.Trim());
                consume.Parameters.AddWithValue("zone_id", zoneId);
                object? exp = consume.ExecuteScalar();
                if (exp == null)
                {
                    tx.Rollback();
                    return ZoneTicketConsumeStatus.Invalid;
                }

                expiresUnix = Convert.ToInt64(exp);
            }

            tx.Commit();
            consumed = new ConsumedZoneTicket(account.Trim(), ticketCharacterId, expiresUnix);
            return ZoneTicketConsumeStatus.Ok;
        }
        catch
        {
            if (tx.Connection != null)
            {
                try { tx.Rollback(); } catch { /* best effort */ }
            }

            throw;
        }
    }

    static long ReadDatabaseUnixMs(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "SELECT floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    static PunishmentSnapshot? ReadPunishmentSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx)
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
            return null;
        int schemaVersion = reader.GetInt32(0);
        string json = reader.GetString(1);
        reader.Close();
        string where = $"database world_state system='{PunishmentStateJson.System}' in zone ticket consume";
        return WorldStatePunishments.ParsePunishmentDocument(schemaVersion, json, where);
    }
}
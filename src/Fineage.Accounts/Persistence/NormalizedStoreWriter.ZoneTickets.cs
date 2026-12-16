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
            string rowAccount;
            string rowZone;
            bool alreadyConsumed;
            bool isLive;
            using (var select = conn.CreateCommand())
            {
                select.Transaction = tx;
                select.CommandText =
                    """
                    SELECT account_id, zone_id, consumed_at IS NOT NULL, expires_at > clock_timestamp()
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

                rowAccount = reader.GetString(0);
                rowZone = reader.GetString(1);
                alreadyConsumed = reader.GetBoolean(2);
                isLive = reader.GetBoolean(3);
                reader.Close();
            }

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

            int consumedCharacterId;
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
                    RETURNING character_id, floor(extract(epoch FROM expires_at))::bigint
                    """;
                consume.Parameters.AddWithValue("hash", tokenHash);
                consume.Parameters.AddWithValue("account", account.Trim());
                consume.Parameters.AddWithValue("zone_id", zoneId);
                using var reader = consume.ExecuteReader();
                if (!reader.Read())
                {
                    tx.Rollback();
                    return ZoneTicketConsumeStatus.Invalid;
                }

                consumedCharacterId = reader.GetInt32(0);
                expiresUnix = reader.GetInt64(1);
                reader.Close();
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
                character.Parameters.AddWithValue("id", consumedCharacterId);
                character.Parameters.AddWithValue("account", account.Trim());
                if (character.ExecuteScalar() == null)
                {
                    tx.Rollback();
                    throw new InvalidOperationException(
                        $"zone ticket consumed for missing or pending-delete character id={consumedCharacterId} account={account}");
                }
            }

            tx.Commit();
            consumed = new ConsumedZoneTicket(account.Trim(), consumedCharacterId, expiresUnix);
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
}
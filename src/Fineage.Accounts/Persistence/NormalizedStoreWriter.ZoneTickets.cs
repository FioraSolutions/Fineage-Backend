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
        using var cmd = conn.CreateCommand();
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
        if (!reader.Read())
            return ZoneTicketConsumeStatus.Invalid;

        string outcome = reader.GetString(0);
        if (outcome == "invalid")
            return ZoneTicketConsumeStatus.Invalid;
        if (outcome == "expired")
            return ZoneTicketConsumeStatus.Expired;
        if (outcome == "account_banned")
            return ZoneTicketConsumeStatus.AccountBanned;
        if (outcome != "ok")
            throw new InvalidOperationException($"fineage_consume_zone_ticket returned unknown outcome '{outcome}'");

        string rowAccount = reader.GetString(1);
        int characterId = reader.GetInt32(2);
        string characterName = reader.GetString(3);
        int classId = reader.GetInt32(4);
        int race = reader.GetInt32(5);
        int sex = reader.GetInt32(6);
        long expiresUnix = reader.GetInt64(7);
        reader.Close();

        consumed = new ConsumedZoneTicket(
            rowAccount,
            characterId,
            characterName,
            classId,
            race,
            sex,
            expiresUnix);
        return ZoneTicketConsumeStatus.Ok;
    }
}
using System.Text.Json;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreReader
{
    static readonly JsonSerializerOptions ClanJson = new(JsonSerializerDefaults.Web);

    public readonly record struct ClanWorldGraph(
        IReadOnlyList<ClanRecord> Clans,
        IReadOnlyList<CrestSave> Crests,
        IReadOnlyList<ClanHallSave> ClanHalls,
        IReadOnlyList<CastleSave> Castles,
        IReadOnlyList<SiegeClanSave> SiegeClans,
        IReadOnlyList<ManorProductionSave> ManorProduction,
        IReadOnlyList<ManorProcureSave> ManorProcure,
        IReadOnlyList<SiegableClanHallSave> SiegableClanHalls,
        int NextClanId,
        int NextCrestId);

    public static ClanRecord? TryLoadClan(NpgsqlConnection conn, int clanId)
    {
        if (clanId <= 0)
            return null;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload::text FROM clans WHERE id = @id";
        cmd.Parameters.AddWithValue("id", clanId);
        string? json = cmd.ExecuteScalar() as string;
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ClanRecord>(json, ClanJson);
    }

    public static ClanRecord? TryLoadClanByName(NpgsqlConnection conn, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload::text FROM clans WHERE lower(name) = lower(@name) LIMIT 1";
        cmd.Parameters.AddWithValue("name", name.Trim());
        string? json = cmd.ExecuteScalar() as string;
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ClanRecord>(json, ClanJson);
    }

    /// <summary>Loads a clan row under <c>FOR UPDATE</c> inside the caller's transaction.</summary>
    public static bool IsCharacterListedInAnyClan(NpgsqlConnection conn, NpgsqlTransaction? tx, int characterId)
    {
        if (characterId <= 0)
            return false;
        using var cmd = conn.CreateCommand();
        if (tx != null)
            cmd.Transaction = tx;
        cmd.CommandText =
            """
            SELECT EXISTS (
                SELECT 1
                FROM clans c
                CROSS JOIN LATERAL jsonb_array_elements(coalesce(c.payload->'members', '[]'::jsonb)) AS m
                WHERE (m->>'characterId')::int = @id
            )
            """;
        cmd.Parameters.AddWithValue("id", characterId);
        return cmd.ExecuteScalar() is true;
    }

    public static ClanRecord? TryLoadClanForUpdate(NpgsqlConnection conn, NpgsqlTransaction tx, int clanId)
    {
        if (clanId <= 0)
            return null;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT payload::text FROM clans WHERE id = @id FOR UPDATE";
        cmd.Parameters.AddWithValue("id", clanId);
        string? json = cmd.ExecuteScalar() as string;
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ClanRecord>(json, ClanJson);
    }

    public static ClanWorldGraph LoadClanWorld(NpgsqlConnection conn)
    {
        var clans = LoadClans(conn);
        var crests = LoadCrests(conn);
        var halls = LoadClanHalls(conn);
        var castles = LoadCastles(conn);
        var siegeClans = LoadSiegeClans(conn);
        var manorProduction = LoadManorProduction(conn);
        var manorProcure = LoadManorProcure(conn);
        var siegableHalls = LoadSiegableClanHalls(conn);
        int nextClan = Math.Max((int)ReadMetaLong(conn, "next_clan_id", 1), clans.Count == 0 ? 1 : clans.Max(c => c.Id) + 1);
        int nextCrest = crests.Count == 0 ? 1 : crests.Max(c => c.Id) + 1;
        return new ClanWorldGraph(
            clans, crests, halls, castles, siegeClans, manorProduction, manorProcure, siegableHalls, nextClan, nextCrest);
    }

    static long ReadMetaLong(NpgsqlConnection conn, string key, long defaultValue)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value_bigint FROM store_meta WHERE key = @key";
        cmd.Parameters.AddWithValue("key", key);
        object? raw = cmd.ExecuteScalar();
        return raw is long l ? l : defaultValue;
    }

    static List<ClanRecord> LoadClans(NpgsqlConnection conn)
    {
        var rows = new List<ClanRecord>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload::text FROM clans ORDER BY id";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string json = reader.GetString(0);
            var clan = JsonSerializer.Deserialize<ClanRecord>(json, ClanJson);
            if (clan != null)
                rows.Add(clan);
        }

        return rows;
    }

    static List<CrestSave> LoadCrests(NpgsqlConnection conn)
    {
        var rows = new List<CrestSave>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, kind, data FROM clan_crests ORDER BY id";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new CrestSave(reader.GetInt32(0), reader.GetInt32(1), reader.GetFieldValue<byte[]>(2)));
        }

        return rows;
    }

    static List<ClanHallSave> LoadClanHalls(NpgsqlConnection conn)
    {
        var rows = new List<ClanHallSave>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT payload::text
            FROM clan_halls
            ORDER BY id
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string json = reader.GetString(0);
            var hall = JsonSerializer.Deserialize<ClanHallSave>(json, ClanJson);
            if (hall != null)
                rows.Add(hall);
        }

        return rows;
    }

    static List<CastleSave> LoadCastles(NpgsqlConnection conn)
    {
        var rows = new List<CastleSave>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload::text
            FROM castles
            ORDER BY id
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            int id = reader.GetInt32(0);
            int owner = reader.GetInt32(1);
            int tax = reader.GetInt32(2);
            long treasury = reader.GetInt64(3);
            long siege = reader.GetInt64(4);
            string payload = reader.IsDBNull(5) ? "{}" : reader.GetString(5);
            CastleSave? fromPayload = JsonSerializer.Deserialize<CastleSave>(payload, ClanJson);
            rows.Add(fromPayload is null
                ? new CastleSave(id, owner, tax, siege, false, false, false, 0, treasury)
                : fromPayload with
                {
                    Id = id,
                    OwnerClanId = owner,
                    TaxPercent = tax,
                    Treasury = treasury,
                    SiegeUnixMs = siege > 0 ? siege : fromPayload.SiegeUnixMs
                });
        }

        return rows;
    }

    static List<SiegeClanSave> LoadSiegeClans(NpgsqlConnection conn)
    {
        var rows = new List<SiegeClanSave>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT castle_id, clan_id, side FROM siege_clans ORDER BY castle_id, clan_id";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            rows.Add(new SiegeClanSave(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
        return rows;
    }

    static List<ManorProductionSave> LoadManorProduction(NpgsqlConnection conn)
    {
        var rows = new List<ManorProductionSave>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT castle_id, seed_id, amount, start_amount, price, next_period
            FROM castle_manor_production
            ORDER BY castle_id, seed_id
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new ManorProductionSave(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                reader.GetInt64(4),
                reader.GetBoolean(5)));
        }

        return rows;
    }

    static List<ManorProcureSave> LoadManorProcure(NpgsqlConnection conn)
    {
        var rows = new List<ManorProcureSave>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT castle_id, crop_id, amount, start_amount, price, reward_type, next_period
            FROM castle_manor_procure
            ORDER BY castle_id, crop_id
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new ManorProcureSave(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                reader.GetInt64(4),
                reader.GetInt32(5),
                reader.GetBoolean(6)));
        }

        return rows;
    }

    static List<SiegableClanHallSave> LoadSiegableClanHalls(NpgsqlConnection conn)
    {
        var rows = new List<SiegableClanHallSave>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, owner_clan_id, next_siege_unix_ms, payload::text
            FROM siegable_clan_halls
            ORDER BY id
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            int id = reader.GetInt32(0);
            int owner = reader.GetInt32(1);
            long nextSiege = reader.GetInt64(2);
            string payload = reader.IsDBNull(3) ? "{}" : reader.GetString(3);
            SiegableClanHallSave? fromPayload = JsonSerializer.Deserialize<SiegableClanHallSave>(payload, ClanJson);
            rows.Add(fromPayload is null
                ? new SiegableClanHallSave(id, owner, nextSiege, false, false, 0)
                : fromPayload with
                {
                    Id = id,
                    OwnerClanId = owner,
                    NextSiegeUnixMs = nextSiege > 0 ? nextSiege : fromPayload.NextSiegeUnixMs
                });
        }

        return rows;
    }
}
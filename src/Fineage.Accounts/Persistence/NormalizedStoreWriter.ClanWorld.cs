using System.Text.Json;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreWriter
{
    static readonly JsonSerializerOptions ClanWorldJson = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// One-time safety net: legacy imports marked <c>snapshot_imported</c> before castle/manor rows were mirrored on
    /// every zone write. Re-project clan-world SQL from backup JSON when those tables are still empty.
    /// </summary>
    public static void EnsureClanWorldMirroredFromSnapshot(NpgsqlConnection conn, string snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
            return;

        using var doc = JsonDocument.Parse(snapshotJson);
        var root = doc.RootElement;
        if (!ClanWorldSqlEmpty(conn) || !SnapshotHasClanWorld(root))
            return;

        using var tx = conn.BeginTransaction();
        SyncClanWorldFromSnapshot(conn, tx, root);
        tx.Commit();
    }

    static bool ClanWorldSqlEmpty(NpgsqlConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT
                (SELECT count(*) FROM castles) AS castles,
                (SELECT count(*) FROM siege_clans) AS siege,
                (SELECT count(*) FROM castle_manor_production) AS manor_prod,
                (SELECT count(*) FROM siegable_clan_halls) AS siegable
            """;
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return false;
        long castles = reader.GetInt64(0);
        long siege = reader.GetInt64(1);
        long manor = reader.GetInt64(2);
        long siegable = reader.GetInt64(3);
        return castles == 0 && siege == 0 && manor == 0 && siegable == 0;
    }

    internal static bool SnapshotHasClanWorld(JsonElement root) =>
        root.TryGetProperty("castles", out var castles) && castles.ValueKind == JsonValueKind.Array && castles.GetArrayLength() > 0
        || root.TryGetProperty("siegeClans", out var siege) && siege.ValueKind == JsonValueKind.Array && siege.GetArrayLength() > 0
        || root.TryGetProperty("manorProduction", out var prod) && prod.ValueKind == JsonValueKind.Array && prod.GetArrayLength() > 0
        || root.TryGetProperty("manorProcure", out var proc) && proc.ValueKind == JsonValueKind.Array && proc.GetArrayLength() > 0
        || root.TryGetProperty("siegableClanHalls", out var halls) && halls.ValueKind == JsonValueKind.Array && halls.GetArrayLength() > 0;

    internal static void SyncClanWorldFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement root)
    {
        if (root.TryGetProperty("castles", out var castles) && castles.ValueKind == JsonValueKind.Array && castles.GetArrayLength() > 0)
        {
            Exec(conn, tx, "DELETE FROM castles");
            Exec(conn, tx, "DELETE FROM siege_clans");
            Exec(conn, tx, "DELETE FROM castle_manor_production");
            Exec(conn, tx, "DELETE FROM castle_manor_procure");
            Exec(conn, tx, "DELETE FROM siegable_clan_halls");

            foreach (var castle in castles.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    """
                    INSERT INTO castles (id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload)
                    VALUES (@id, @owner, @tax, @treasury, @siege, @payload::jsonb)
                    """;
                ins.Parameters.AddWithValue("id", castle.GetProperty("id").GetInt32());
                ins.Parameters.AddWithValue("owner", castle.TryGetProperty("ownerClanId", out var o) ? o.GetInt32() : 0);
                ins.Parameters.AddWithValue("tax", castle.TryGetProperty("taxPercent", out var t) ? t.GetInt32() : 0);
                ins.Parameters.AddWithValue("treasury", castle.TryGetProperty("treasury", out var m) ? m.GetInt64() : 0L);
                ins.Parameters.AddWithValue("siege", castle.TryGetProperty("siegeUnixMs", out var d) ? d.GetInt64() : 0L);
                ins.Parameters.AddWithValue("payload", castle.GetRawText());
                ins.ExecuteNonQuery();
            }

            if (root.TryGetProperty("siegeClans", out var siegeClans) && siegeClans.ValueKind == JsonValueKind.Array)
                InsertSiegeClansFromJson(conn, tx, siegeClans);

            SyncManorArraysFromSnapshot(conn, tx, root);

            if (root.TryGetProperty("siegableClanHalls", out var siegable) && siegable.ValueKind == JsonValueKind.Array)
                ReplaceSiegableClanHallsFromJson(conn, tx, siegable);

            return;
        }

        if (root.TryGetProperty("manorProduction", out _) || root.TryGetProperty("manorProcure", out _))
            SyncManorArraysFromSnapshot(conn, tx, root);

        if (root.TryGetProperty("siegeClans", out var legacySiege) && legacySiege.ValueKind == JsonValueKind.Array && legacySiege.GetArrayLength() > 0)
        {
            Exec(conn, tx, "DELETE FROM siege_clans");
            InsertSiegeClansFromJson(conn, tx, legacySiege);
        }

        if (root.TryGetProperty("siegableClanHalls", out var legacySiegable) && legacySiegable.ValueKind == JsonValueKind.Array && legacySiegable.GetArrayLength() > 0)
            ReplaceSiegableClanHallsFromJson(conn, tx, legacySiegable);
    }

    static void SyncManorArraysFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement root)
    {
        if (root.TryGetProperty("manorProduction", out var production) && production.ValueKind == JsonValueKind.Array)
        {
            Exec(conn, tx, "DELETE FROM castle_manor_production");
            foreach (var row in production.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    "INSERT INTO castle_manor_production (castle_id, seed_id, amount, start_amount, price, next_period) " +
                    "VALUES (@castle, @seed, @amount, @start, @price, @next) ON CONFLICT DO NOTHING";
                ins.Parameters.AddWithValue("castle", row.GetProperty("castleId").GetInt32());
                ins.Parameters.AddWithValue("seed", row.GetProperty("seedId").GetInt32());
                ins.Parameters.AddWithValue("amount", row.GetProperty("amount").GetInt64());
                ins.Parameters.AddWithValue("start", row.GetProperty("startAmount").GetInt64());
                ins.Parameters.AddWithValue("price", row.GetProperty("price").GetInt64());
                ins.Parameters.AddWithValue("next", row.GetProperty("nextPeriod").GetBoolean());
                ins.ExecuteNonQuery();
            }
        }

        if (root.TryGetProperty("manorProcure", out var procure) && procure.ValueKind == JsonValueKind.Array)
        {
            Exec(conn, tx, "DELETE FROM castle_manor_procure");
            foreach (var row in procure.EnumerateArray())
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    "INSERT INTO castle_manor_procure (castle_id, crop_id, amount, start_amount, price, reward_type, next_period) " +
                    "VALUES (@castle, @crop, @amount, @start, @price, @reward, @next) ON CONFLICT DO NOTHING";
                ins.Parameters.AddWithValue("castle", row.GetProperty("castleId").GetInt32());
                ins.Parameters.AddWithValue("crop", row.GetProperty("cropId").GetInt32());
                ins.Parameters.AddWithValue("amount", row.GetProperty("amount").GetInt64());
                ins.Parameters.AddWithValue("start", row.GetProperty("startAmount").GetInt64());
                ins.Parameters.AddWithValue("price", row.GetProperty("price").GetInt64());
                ins.Parameters.AddWithValue("reward", (short)row.GetProperty("rewardType").GetInt32());
                ins.Parameters.AddWithValue("next", row.GetProperty("nextPeriod").GetBoolean());
                ins.ExecuteNonQuery();
            }
        }
    }

    static void InsertSiegeClansFromJson(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement siegeClans)
    {
        foreach (var row in siegeClans.EnumerateArray())
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                "INSERT INTO siege_clans (castle_id, clan_id, side) VALUES (@castle, @clan, @side) " +
                "ON CONFLICT (castle_id, clan_id) DO NOTHING";
            ins.Parameters.AddWithValue("castle", row.GetProperty("castleId").GetInt32());
            ins.Parameters.AddWithValue("clan", row.GetProperty("clanId").GetInt32());
            ins.Parameters.AddWithValue("side", (short)row.GetProperty("side").GetInt32());
            ins.ExecuteNonQuery();
        }
    }

    public static void ReplaceCastles(NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<CastleSave> castles)
    {
        Exec(conn, tx, "DELETE FROM castles");
        int insertIndex = 0;
        foreach (var castle in castles)
        {
            insertIndex++;
            int? failAfter = PostgresPersistenceTestHooks.TestFailCastleInsertAfterCount.Value;
            if (failAfter == insertIndex)
            {
                throw new InvalidOperationException(
                    $"NormalizedStoreWriter test hook: simulated failure on castle INSERT {insertIndex}");
            }

            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO castles (id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload, updated_at)
                VALUES (@id, @owner, @tax, @treasury, @siege, @payload::jsonb, now())
                ON CONFLICT (id) DO UPDATE SET
                    owner_clan_id = excluded.owner_clan_id,
                    tax_percent = excluded.tax_percent,
                    treasury = excluded.treasury,
                    siege_unix_ms = excluded.siege_unix_ms,
                    payload = excluded.payload,
                    updated_at = now()
                """;
            ins.Parameters.AddWithValue("id", castle.Id);
            ins.Parameters.AddWithValue("owner", castle.OwnerClanId);
            ins.Parameters.AddWithValue("tax", castle.TaxPercent);
            ins.Parameters.AddWithValue("treasury", castle.Treasury);
            ins.Parameters.AddWithValue("siege", castle.SiegeUnixMs);
            ins.Parameters.AddWithValue("payload", JsonSerializer.Serialize(castle, ClanWorldJson));
            ins.ExecuteNonQuery();
        }
    }

    public static void ReplaceSiegeClans(NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<SiegeClanSave> clans)
    {
        Exec(conn, tx, "DELETE FROM siege_clans");
        foreach (var row in clans)
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                "INSERT INTO siege_clans (castle_id, clan_id, side) VALUES (@castle, @clan, @side)";
            ins.Parameters.AddWithValue("castle", row.CastleId);
            ins.Parameters.AddWithValue("clan", row.ClanId);
            ins.Parameters.AddWithValue("side", (short)row.Side);
            ins.ExecuteNonQuery();
        }
    }

    public static void ReplaceManor(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        IReadOnlyList<ManorProductionSave> production,
        IReadOnlyList<ManorProcureSave> procure)
    {
        Exec(conn, tx, "DELETE FROM castle_manor_production");
        foreach (var row in production)
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO castle_manor_production (castle_id, seed_id, amount, start_amount, price, next_period)
                VALUES (@castle, @seed, @amount, @start, @price, @next)
                """;
            ins.Parameters.AddWithValue("castle", row.CastleId);
            ins.Parameters.AddWithValue("seed", row.SeedId);
            ins.Parameters.AddWithValue("amount", row.Amount);
            ins.Parameters.AddWithValue("start", row.StartAmount);
            ins.Parameters.AddWithValue("price", row.Price);
            ins.Parameters.AddWithValue("next", row.NextPeriod);
            ins.ExecuteNonQuery();
        }

        Exec(conn, tx, "DELETE FROM castle_manor_procure");
        foreach (var row in procure)
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO castle_manor_procure (castle_id, crop_id, amount, start_amount, price, reward_type, next_period)
                VALUES (@castle, @crop, @amount, @start, @price, @reward, @next)
                """;
            ins.Parameters.AddWithValue("castle", row.CastleId);
            ins.Parameters.AddWithValue("crop", row.CropId);
            ins.Parameters.AddWithValue("amount", row.Amount);
            ins.Parameters.AddWithValue("start", row.StartAmount);
            ins.Parameters.AddWithValue("price", row.Price);
            ins.Parameters.AddWithValue("reward", (short)row.RewardType);
            ins.Parameters.AddWithValue("next", row.NextPeriod);
            ins.ExecuteNonQuery();
        }
    }

    public static void ReplaceSiegableClanHalls(NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<SiegableClanHallSave> halls)
    {
        Exec(conn, tx, "DELETE FROM siegable_clan_halls");
        foreach (var hall in halls)
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO siegable_clan_halls (id, owner_clan_id, next_siege_unix_ms, payload, updated_at)
                VALUES (@id, @owner, @next, @payload::jsonb, now())
                ON CONFLICT (id) DO UPDATE SET
                    owner_clan_id = excluded.owner_clan_id,
                    next_siege_unix_ms = excluded.next_siege_unix_ms,
                    payload = excluded.payload,
                    updated_at = now()
                """;
            ins.Parameters.AddWithValue("id", hall.Id);
            ins.Parameters.AddWithValue("owner", hall.OwnerClanId);
            ins.Parameters.AddWithValue("next", hall.NextSiegeUnixMs);
            ins.Parameters.AddWithValue("payload", JsonSerializer.Serialize(hall, ClanWorldJson));
            ins.ExecuteNonQuery();
        }
    }

    static void ReplaceSiegableClanHallsFromJson(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement halls)
    {
        Exec(conn, tx, "DELETE FROM siegable_clan_halls");
        foreach (var hall in halls.EnumerateArray())
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO siegable_clan_halls (id, owner_clan_id, next_siege_unix_ms, payload)
                VALUES (@id, @owner, @next, @payload::jsonb)
                """;
            ins.Parameters.AddWithValue("id", hall.GetProperty("id").GetInt32());
            ins.Parameters.AddWithValue("owner", hall.TryGetProperty("ownerClanId", out var o) ? o.GetInt32() : 0);
            ins.Parameters.AddWithValue("next", hall.TryGetProperty("nextSiegeUnixMs", out var n) ? n.GetInt64() : 0L);
            ins.Parameters.AddWithValue("payload", hall.GetRawText());
            ins.ExecuteNonQuery();
        }
    }
}
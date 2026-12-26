using System.Text.Json;
using Fineage.Protocol.Telemetry;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreWriter
{
    /// <summary>Stable advisory lock for the one-time clan-world upgrade import (Login and Zone may boot together).</summary>
    public const long ClanWorldImportAdvisoryLockKey = 87_201_402;

    /// <summary>
    /// One-time upgrade: per-group SQL wins; empty SQL + snapshot data imports insert-only; sets
    /// <see cref="NormalizedStoreMeta.ClanWorldImportedKey"/> in the same transaction.
    /// </summary>
    public static void RunClanWorldUpgradeImport(NpgsqlConnection conn, string? snapshotJson)
    {
        using var tx = conn.BeginTransaction();
        using (var lockCmd = conn.CreateCommand())
        {
            lockCmd.Transaction = tx;
            lockCmd.CommandText = "SELECT pg_advisory_xact_lock(@key)";
            lockCmd.Parameters.AddWithValue("key", ClanWorldImportAdvisoryLockKey);
            lockCmd.ExecuteNonQuery();
        }

        if (NormalizedStoreMeta.HasClanWorldImported(conn))
        {
            tx.Commit();
            return;
        }

        JsonElement? snapshotRoot = null;
        if (!string.IsNullOrWhiteSpace(snapshotJson))
        {
            using var doc = JsonDocument.Parse(snapshotJson);
            snapshotRoot = doc.RootElement.Clone();
        }

        if (snapshotRoot is { } root)
        {
            if (GroupEmpty(conn, "clans") && SnapshotHasClans(root))
            {
                ImportClansFromSnapshot(conn, tx, root);
                LogImport("clans", TableCount(conn, "clans"));
            }

            if (GroupEmpty(conn, "clan_crests") && root.TryGetProperty("crests", out var crests)
                && crests.ValueKind == JsonValueKind.Array && crests.GetArrayLength() > 0)
            {
                ImportCrestsFromSnapshot(conn, tx, crests);
                LogImport("clan_crests", TableCount(conn, "clan_crests"));
            }

            if (GroupEmpty(conn, "clan_halls") && root.TryGetProperty("clanHalls", out var halls)
                && halls.ValueKind == JsonValueKind.Array && halls.GetArrayLength() > 0)
            {
                ImportClanHallsFromSnapshot(conn, tx, halls);
                LogImport("clan_halls", TableCount(conn, "clan_halls"));
            }

            if (GroupEmpty(conn, "castles") && root.TryGetProperty("castles", out var castles)
                && castles.ValueKind == JsonValueKind.Array && castles.GetArrayLength() > 0)
            {
                ImportCastlesFromSnapshot(conn, tx, castles);
                LogImport("castles", TableCount(conn, "castles"));
            }

            if (GroupEmpty(conn, "siege_clans") && root.TryGetProperty("siegeClans", out var siege)
                && siege.ValueKind == JsonValueKind.Array && siege.GetArrayLength() > 0)
            {
                ImportSiegeClansFromSnapshot(conn, tx, siege);
                LogImport("siege_clans", TableCount(conn, "siege_clans"));
            }

            if (ManorGroupEmpty(conn) && (root.TryGetProperty("manorProduction", out _) || root.TryGetProperty("manorProcure", out _)))
            {
                ImportManorFromSnapshot(conn, tx, root);
                LogImport("castle_manor", TableCount(conn, "castle_manor_production") + TableCount(conn, "castle_manor_procure"));
            }

            if (GroupEmpty(conn, "siegable_clan_halls") && root.TryGetProperty("siegableClanHalls", out var siegable)
                && siegable.ValueKind == JsonValueKind.Array && siegable.GetArrayLength() > 0)
            {
                ImportSiegableClanHallsFromSnapshot(conn, tx, siegable);
                LogImport("siegable_clan_halls", TableCount(conn, "siegable_clan_halls"));
            }
        }

        if (GroupEmpty(conn, "castles"))
            SeedStaticCastles(conn, tx);

        NormalizedStoreMeta.MarkClanWorldImported(conn, tx);
        tx.Commit();
    }

    static void LogImport(string group, long rowCount) =>
        FineageLogging.Write("accounts", "info", "clan_world_upgrade_imported",
            ("group", group), ("rows", rowCount));

    static bool GroupEmpty(NpgsqlConnection conn, string table) => TableCount(conn, table) == 0;

    static bool ManorGroupEmpty(NpgsqlConnection conn) =>
        GroupEmpty(conn, "castle_manor_production") && GroupEmpty(conn, "castle_manor_procure");

    static long TableCount(NpgsqlConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT count(*) FROM {table}";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    static bool SnapshotHasClans(JsonElement root) =>
        root.TryGetProperty("clans", out var clans) && clans.ValueKind == JsonValueKind.Array && clans.GetArrayLength() > 0;

    static void ImportClansFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement root)
    {
        if (!root.TryGetProperty("clans", out var clans) || clans.ValueKind != JsonValueKind.Array)
            return;
        foreach (var clan in clans.EnumerateArray())
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO clans (id, name, payload)
                VALUES (@id, @name, @payload::jsonb)
                ON CONFLICT (id) DO NOTHING
                """;
            ins.Parameters.AddWithValue("id", clan.GetProperty("id").GetInt32());
            ins.Parameters.AddWithValue("name", clan.GetProperty("name").GetString() ?? "");
            ins.Parameters.AddWithValue("payload", clan.GetRawText());
            ins.ExecuteNonQuery();
        }
    }

    static void ImportCrestsFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement crests)
    {
        foreach (var crest in crests.EnumerateArray())
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO clan_crests (id, kind, data) VALUES (@id, @kind, @data) ON CONFLICT DO NOTHING";
            ins.Parameters.AddWithValue("id", crest.GetProperty("id").GetInt32());
            ins.Parameters.AddWithValue("kind", (short)crest.GetProperty("kind").GetInt32());
            ins.Parameters.AddWithValue("data", crest.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String
                ? data.GetBytesFromBase64()
                : Array.Empty<byte>());
            ins.ExecuteNonQuery();
        }
    }

    static void ImportClanHallsFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement halls)
    {
        foreach (var hall in halls.EnumerateArray())
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                "INSERT INTO clan_halls (id, owner_clan_id, paid_until_unix_ms, auction_end_unix_ms, payload) " +
                "VALUES (@id, @owner, @paid, @end, @payload::jsonb) ON CONFLICT DO NOTHING";
            ins.Parameters.AddWithValue("id", hall.GetProperty("id").GetInt32());
            ins.Parameters.AddWithValue("owner", hall.TryGetProperty("ownerClanId", out var o) ? o.GetInt32() : 0);
            ins.Parameters.AddWithValue("paid", hall.TryGetProperty("paidUntilUnixMs", out var p) ? p.GetInt64() : 0L);
            ins.Parameters.AddWithValue("end", hall.TryGetProperty("auctionEndUnixMs", out var e) ? e.GetInt64() : 0L);
            ins.Parameters.AddWithValue("payload", hall.GetRawText());
            ins.ExecuteNonQuery();
        }
    }

    static void ImportCastlesFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement castles)
    {
        foreach (var castle in castles.EnumerateArray())
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO castles (id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload)
                VALUES (@id, @owner, @tax, @treasury, @siege, @payload::jsonb)
                ON CONFLICT DO NOTHING
                """;
            ins.Parameters.AddWithValue("id", castle.GetProperty("id").GetInt32());
            ins.Parameters.AddWithValue("owner", castle.TryGetProperty("ownerClanId", out var o) ? o.GetInt32() : 0);
            ins.Parameters.AddWithValue("tax", castle.TryGetProperty("taxPercent", out var t) ? t.GetInt32() : 0);
            ins.Parameters.AddWithValue("treasury", castle.TryGetProperty("treasury", out var m) ? m.GetInt64() : 0L);
            ins.Parameters.AddWithValue("siege", castle.TryGetProperty("siegeUnixMs", out var d) ? d.GetInt64() : 0L);
            ins.Parameters.AddWithValue("payload", castle.GetRawText());
            ins.ExecuteNonQuery();
        }
    }

    static void ImportSiegeClansFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement siegeClans) =>
        InsertSiegeClansFromJson(conn, tx, siegeClans);

    static void ImportManorFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement root)
    {
        SyncManorArraysFromSnapshot(conn, tx, root);
    }

    static void ImportSiegableClanHallsFromSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, JsonElement halls)
    {
        foreach (var hall in halls.EnumerateArray())
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO siegable_clan_halls (id, owner_clan_id, next_siege_unix_ms, payload)
                VALUES (@id, @owner, @next, @payload::jsonb)
                ON CONFLICT DO NOTHING
                """;
            ins.Parameters.AddWithValue("id", hall.GetProperty("id").GetInt32());
            ins.Parameters.AddWithValue("owner", hall.TryGetProperty("ownerClanId", out var o) ? o.GetInt32() : 0);
            ins.Parameters.AddWithValue("next", hall.TryGetProperty("nextSiegeUnixMs", out var n) ? n.GetInt64() : 0L);
            ins.Parameters.AddWithValue("payload", hall.GetRawText());
            ins.ExecuteNonQuery();
        }
    }

    public static void SeedStaticCastles(NpgsqlConnection conn, NpgsqlTransaction? tx)
    {
        foreach (var castle in InterludeCastleCatalog.DefaultCastles())
        {
            using var ins = conn.CreateCommand();
            if (tx != null)
                ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO castles (id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload)
                VALUES (@id, 0, 0, 0, 0, @payload::jsonb)
                ON CONFLICT (id) DO NOTHING
                """;
            ins.Parameters.AddWithValue("id", castle.Id);
            ins.Parameters.AddWithValue("payload", JsonSerializer.Serialize(castle, ClanWorldJson));
            ins.ExecuteNonQuery();
        }
    }

    /// <summary>Clears dynamic SQL-owned clan-world state while keeping the static castle catalog rows.</summary>
    public static void ClearDynamicClanWorldState(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        Exec(conn, tx, "DELETE FROM clans");
        Exec(conn, tx, "DELETE FROM clan_crests");
        Exec(conn, tx, "DELETE FROM clan_halls");
        Exec(conn, tx, "DELETE FROM siege_clans");
        Exec(conn, tx, "DELETE FROM castle_manor_production");
        Exec(conn, tx, "DELETE FROM castle_manor_procure");
        Exec(conn, tx, "DELETE FROM siegable_clan_halls");
        Exec(conn, tx, "UPDATE castles SET owner_clan_id = 0, tax_percent = 0, treasury = 0, siege_unix_ms = 0, payload = '{}'::jsonb");
        SeedStaticCastles(conn, tx);
    }
}
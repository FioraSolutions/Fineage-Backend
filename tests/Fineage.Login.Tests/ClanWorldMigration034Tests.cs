using System.Globalization;
using Fineage.Accounts;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>Migration 034: when <c>store_snapshot.castles</c> is non-empty, all five clan-world SQL mirrors are replaced from snapshot.</summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class ClanWorldMigration034Tests
{
    const string Migration034 = "034_siegable_clan_halls.sql";

    [Fact]
    public void Migration_034_replaces_castles_and_clears_stale_siege_and_manor_from_snapshot()
    {
        using var db = PostgresTestSchema.Create();
        string directory = Path.Combine(Path.GetTempPath(), "fineage-034-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
        try
        {
            CopyMigrations(directory, include034: false);
            var pre = new MigrationRunner(MigrationCatalog.Load(directory));
            using (var conn = db.OpenConnection())
                pre.Apply(new NpgsqlMigrationDatabase(conn));

            const int ownerClanId = 42;
            const long treasury = 5_000_000L;
            string snapshotJson =
                $$"""
                {
                  "castles":[{"id":1,"ownerClanId":{{ownerClanId}},"taxPercent":15,"treasury":{{treasury.ToString(CultureInfo.InvariantCulture)}},"siegeUnixMs":0}],
                  "siegeClans":[],
                  "manorProduction":[],
                  "manorProcure":[]
                }
                """;

            db.Execute(
                """
                INSERT INTO store_snapshot (id, payload) VALUES (1, @payload::jsonb)
                ON CONFLICT (id) DO UPDATE SET payload = excluded.payload
                """,
                ("payload", snapshotJson));
            db.Execute(
                """
                INSERT INTO castles (id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload)
                VALUES (1, 0, 0, 0, 0, '{}'::jsonb)
                """);
            db.Execute("INSERT INTO siege_clans (castle_id, clan_id, side) VALUES (1, 99, 1)");
            db.Execute(
                """
                INSERT INTO castle_manor_production (castle_id, seed_id, amount, start_amount, price, next_period)
                VALUES (1, 5016, 10, 10, 5, false)
                """);
            db.Execute(
                """
                INSERT INTO castle_manor_procure (castle_id, crop_id, amount, start_amount, price, reward_type, next_period)
                VALUES (1, 1864, 20, 20, 3, 1, false)
                """);

            Assert.Equal(1, db.ScalarLong("SELECT count(*) FROM siege_clans"));
            Assert.Equal(1, db.ScalarLong("SELECT count(*) FROM castle_manor_production"));

            CopyMigrations(directory, include034: true);
            var upgraded = new MigrationRunner(MigrationCatalog.Load(directory));
            using (var conn = db.OpenConnection())
                upgraded.Apply(new NpgsqlMigrationDatabase(conn));

            Assert.Equal(ownerClanId, db.ScalarLong("SELECT owner_clan_id FROM castles WHERE id = 1"));
            Assert.Equal(treasury, db.ScalarLong("SELECT treasury FROM castles WHERE id = 1"));
            Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM siege_clans"));
            Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM castle_manor_production"));
            Assert.Equal(0, db.ScalarLong("SELECT count(*) FROM castle_manor_procure"));
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup.
            }
        }
    }

    static void CopyMigrations(string directory, bool include034)
    {
        string migrationPath = Path.Combine(directory, Migration034);
        if (!include034 && File.Exists(migrationPath))
            File.Delete(migrationPath);

        string source = MigrationCatalog.FindApplicationMigrationsDirectory();
        foreach (string file in Directory.EnumerateFiles(source, "*.sql"))
        {
            if (!include034 && string.Equals(Path.GetFileName(file), Migration034, StringComparison.Ordinal))
                continue;
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)), overwrite: true);
        }
    }
}
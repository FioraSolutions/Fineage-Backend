using Fineage.Accounts;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// The one-time backfill in migration 027 (#1224): on a database that predates the normalized tables, the only copy of
/// a recipe book, friend list and block list lives in <c>store_snapshot</c> JSON. Applying the migration must move
/// those rows into <c>character_recipes</c> / <c>character_friends</c> / <c>character_blocked</c> instead of dropping
/// them at the next write. The insert is guarded to fill gaps only, so a live row must never be overwritten.
/// </summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class RecipesAndSocialSnapshotMigrationTests
{
    const string SnapshotBackfill = "027_character_recipes_and_social.sql";

    [Fact]
    public void Snapshot_only_recipes_and_social_lists_survive_migration_027()
    {
        using var db = PostgresTestSchema.Create();
        string account = "snap" + db.Suffix;
        string name = "Legacy" + db.Suffix;
        string directory = Path.Combine(Path.GetTempPath(), "fineage-027-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
        try
        {
            // Phase 1: the pre-027 schema (a temp catalog without the backfill file). Seed the character row and the
            // snapshot that still holds the only copies.
            CopyMigrations(directory, includeBackfill: false);
            var runner = new MigrationRunner(MigrationCatalog.Load(directory));
            using (var conn = db.OpenConnection())
            {
                runner.Apply(new NpgsqlMigrationDatabase(conn));
                SeedLegacyCharacter(db, account, name);
            }

            // Phase 2: the real upgrade path — the shipped catalog gains 027 and the runner applies it.
            CopyMigrations(directory, includeBackfill: true);
            var upgraded = new MigrationRunner(MigrationCatalog.Load(directory));
            using (var conn = db.OpenConnection())
                upgraded.Apply(new NpgsqlMigrationDatabase(conn));

            Assert.Equal(2, db.ScalarLong("SELECT count(*) FROM character_recipes"));
            Assert.Equal(1, db.ScalarLong("SELECT count(*) FROM character_friends"));
            Assert.Equal(1, db.ScalarLong("SELECT count(*) FROM character_blocked"));
            Assert.Equal("true", db.ScalarText("SELECT block_all::text FROM characters WHERE name = @n", ("n", name)));
            Assert.Equal(23, db.ScalarLong("SELECT min(recipe_id) FROM character_recipes"));
            Assert.Equal(42, db.ScalarLong("SELECT max(recipe_id) FROM character_recipes"));
            Assert.Equal("Friend", db.ScalarText("SELECT friend_name FROM character_friends"));
            Assert.Equal("Blocked", db.ScalarText("SELECT blocked_name FROM character_blocked"));

            // One-time means once: re-applying the same file (a redeploy, a retried upgrade) must be a no-op, not a
            // second copy fighting the rows a live store has since written.
            using (var conn = db.OpenConnection())
            {
                var script = upgraded.Catalog.Scripts.Single(s => s.Id == SnapshotBackfill);
                new NpgsqlMigrationDatabase(conn).Apply(script);
            }

            Assert.Equal(2, db.ScalarLong("SELECT count(*) FROM character_recipes"));
            Assert.Equal(1, db.ScalarLong("SELECT count(*) FROM character_friends"));

            // End to end: a fresh store reads the migrated rows back as the character's lists.
            using var store = db.OpenStore();
            var character = store.List(account).Single();
            Assert.Equal([23, 42], character.KnownRecipes);
            Assert.Equal("Friend", Assert.Single(character.Friends!).Name);
            Assert.Equal("Blocked", Assert.Single(character.Blocked!).Name);
            Assert.True(character.BlockAll);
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

    static void CopyMigrations(string directory, bool includeBackfill)
    {
        string backfillPath = Path.Combine(directory, SnapshotBackfill);
        if (!includeBackfill && File.Exists(backfillPath))
            File.Delete(backfillPath);

        string source = MigrationCatalog.FindApplicationMigrationsDirectory();
        foreach (string file in Directory.EnumerateFiles(source, "*.sql"))
        {
            if (!includeBackfill && string.Equals(Path.GetFileName(file), SnapshotBackfill, StringComparison.Ordinal))
                continue;
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)), overwrite: true);
        }
    }

    static void SeedLegacyCharacter(PostgresTestSchema db, string account, string name)
    {
        db.Execute(
            "INSERT INTO accounts (name, password_hash, password_salt, iterations) VALUES (@a, 'h', 's', 1)",
            ("a", account));
        db.Execute(
            """
            INSERT INTO characters (id, account, name, class_id, race, sex, level)
            VALUES (4242, @a, @n, 0, 0, 0, 1)
            """,
            ("a", account), ("n", name));

        // The pre-normalization home: only the snapshot JSON mentions the recipes and the social lists.
        string payload = $$"""
            {"version":1,"accounts":[{"name":"{{account}}","characters":[
              {"id":4242,"knownRecipes":[23,42],
               "friends":[{"objectId":7,"name":"Friend"}],
               "blocked":[{"objectId":8,"name":"Blocked"}],
               "blockAll":true}
            ]}]}
            """;
        db.Execute(
            "INSERT INTO store_snapshot (id, version, payload) VALUES (1, 1, @p::jsonb)",
            ("p", payload));
    }
}

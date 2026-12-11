using Fineage.Accounts;
using Npgsql;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// The one-time snapshot import and what must never resurrect a character.
/// <para>
/// Boot used to decide "is this database initialized" from <c>SELECT EXISTS (SELECT 1 FROM characters)</c>, so a
/// database whose last character had been deleted looked brand new, and boot imported the stale
/// <c>store_snapshot</c> over the normalized tables — the deleted character came back on the next start. The
/// decision now comes from a flag written once, in the same transaction as the import.
/// </para>
/// <para>
/// Two things keep the deleted rows out for good, and both are tested here: the delete rewrites the snapshot in the
/// same step that removes the character, so the snapshot cannot hold what SQL no longer has; and once the one-time
/// import is flagged, a snapshot — however stale — is never read again.
/// </para>
/// <para>Each test owns a schema; nothing here may read or write the shared database.</para>
/// </summary>
[Trait("Category", "Integration")]
public sealed class SnapshotImportBootTests
{
    [Fact]
    public void Deleting_the_last_character_removes_it_from_the_snapshot_and_survives_a_restart()
    {
        using var db = Schema.Create();
        string account = "last" + db.Suffix;
        string name = "Last" + db.Suffix;
        int characterId;

        using (var store = db.Open())
        {
            var service = new LoginService(store, new HandoffTokens(HandoffTokens.DefaultSecret));
            Assert.True(service.Register(account, "secret1").Ok);
            var created = service.CreateHuman(account, name, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            characterId = created.Value!.Id;
            Assert.True(db.SnapshotMentions(name));

            var deleted = service.Delete(account, characterId: characterId);
            Assert.True(deleted.Ok, deleted.Message);
            Assert.True(deleted.Value!.HardDeleted);
        }

        // The state that used to trigger the fallback: no characters at all.
        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));

        // Guarantee one: the delete rewrote the snapshot, so it no longer names the character it removed.
        Assert.False(db.SnapshotMentions(name));

        using (var reopened = db.Open())
            Assert.Null(reopened.FindById(account, characterId));
        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));
        Assert.False(db.SnapshotMentions(name));
    }

    [Fact]
    public void A_snapshot_that_still_names_a_deleted_character_cannot_resurrect_it()
    {
        // The flag is the second guarantee, and this test needs the snapshot to lie: the import already ran, so it must
        // never be consulted again, even if some stale writer puts the deleted character back into it.
        using var db = Schema.Create(fresh: true);
        string account = "flag" + db.Suffix;
        string name = "Flag" + db.Suffix;

        using (var store = db.Open())
        {
            var service = new LoginService(store, new HandoffTokens(HandoffTokens.DefaultSecret));
            Assert.True(service.Register(account, "secret1").Ok);
            var created = service.CreateHuman(account, name, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            Assert.True(service.Delete(account, characterId: created.Value!.Id).Ok);
        }

        Assert.False(db.SnapshotMentions(name));
        Assert.True(db.FlagSet());

        // A crashed or lagging writer leaves a snapshot that still has the character. Without the flag this is exactly
        // the input that used to bring it back.
        db.WriteRawSnapshot(account, name);
        Assert.True(db.SnapshotMentions(name));

        using (var reopened = db.Open())
            Assert.Null(reopened.FindByName(account, name));
        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));
    }

    [Fact]
    public void A_database_that_only_has_a_snapshot_imports_it_once_and_remembers()
    {
        // A legacy database: characters live only in store_snapshot, the normalized tables are empty, no flag yet.
        using var db = Schema.Create(fresh: true);
        string account = "legacy" + db.Suffix;
        string name = "Legacy" + db.Suffix;
        db.WriteRawSnapshot(account, name);

        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));
        Assert.False(db.FlagSet());

        using (var store = db.Open())
        {
            var imported = Assert.Single(store.ListAllCharacters(), c => c.Account == account);
            Assert.Equal(name, imported.Name);
        }

        Assert.Equal(1L, db.ScalarLong("SELECT count(*) FROM characters"));
        Assert.True(db.FlagSet());

        // The import is one-time: a second open must not re-run it. Deleting now is final.
        using (var store = db.Open())
        {
            var character = store.FindByName(account, name);
            Assert.NotNull(character);
            Assert.True(store.TryHardDelete(account, character!.Id));
        }

        using (var reopened = db.Open())
            Assert.Null(reopened.FindByName(account, name));
        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));
    }

    /// <summary>A throwaway schema, dropped even when a test fails.</summary>
    sealed class Schema : IDisposable
    {
        Schema(string baseUrl, string name)
        {
            BaseUrl = baseUrl;
            Name = name;
            Url = new NpgsqlConnectionStringBuilder(baseUrl) { SearchPath = name }.ConnectionString;
            Suffix = Guid.NewGuid().ToString("n")[..8];
        }

        public string BaseUrl { get; }
        public string Name { get; }
        public string Url { get; }
        public string Suffix { get; }

        /// <summary>
        /// A schema with migrations applied. <paramref name="fresh"/> clears the import flag and all rows, standing for a
        /// database that predates the normalized tables and still holds its characters only in the snapshot.
        /// </summary>
        public static Schema Create(bool fresh = false)
        {
            string baseUrl = BaseUrlOrSkip();
            string name = "boot_" + Guid.NewGuid().ToString("n")[..10];
            Execute(baseUrl, $"CREATE SCHEMA {name}");
            var schema = new Schema(baseUrl, name);
            if (fresh)
            {
                using var store = PostgresAccountStore.Open(schema.Url);
                schema.Execute(
                    """
                    DELETE FROM character_deleted;
                    DELETE FROM character_items;
                    DELETE FROM characters;
                    DELETE FROM accounts;
                    DELETE FROM store_snapshot;
                    DELETE FROM store_meta WHERE key IN ('snapshot_imported', 'next_character_id', 'next_item_object_id', 'next_clan_id');
                    """);
            }

            return schema;
        }

        public PostgresAccountStore Open() => PostgresAccountStore.Open(Url);

        public void Execute(string sql) => Execute(Url, sql);

        public long ScalarLong(string sql)
        {
            using var conn = new NpgsqlConnection(Url);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar());
        }

        public bool SnapshotMentions(string text)
        {
            using var conn = new NpgsqlConnection(Url);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT coalesce(payload::text, '') FROM store_snapshot WHERE id = 1";
            return (cmd.ExecuteScalar() as string)?.Contains(text, StringComparison.Ordinal) == true;
        }

        public bool FlagSet() =>
            ScalarLong("SELECT count(*) FROM store_meta WHERE key = 'snapshot_imported'") > 0;

        /// <summary>
        /// Writes <c>store_snapshot</c> holding one account and one character, as a legacy database or a lagging writer
        /// would, without touching the normalized tables.
        /// </summary>
        public void WriteRawSnapshot(string account, string characterName)
        {
            var memory = MemoryAccountStore.InMemory();
            Assert.Equal(AddAccountStatus.Created, memory.TryAddAccount(account, "hash", "salt", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, memory.TryAddCharacter(
                account, characterName, 0, 0, 0, out _, items: [new StoredItem(57, 1, -1, 0, 100_001)]));
            string json = memory.ExportSnapshot();

            using var conn = new NpgsqlConnection(Url);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                INSERT INTO store_snapshot (id, version, payload) VALUES (1, 1, @payload::jsonb)
                ON CONFLICT (id) DO UPDATE SET payload = EXCLUDED.payload
                """;
            cmd.Parameters.AddWithValue("payload", json);
            cmd.ExecuteNonQuery();
        }

        public void Dispose()
        {
            try
            {
                Execute($"DROP SCHEMA IF EXISTS {Name} CASCADE");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A failing test must report its own failure; the drop is best-effort here.
            }
        }

        static void Execute(string url, string sql)
        {
            using var conn = new NpgsqlConnection(url);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        static string BaseUrlOrSkip()
        {
            string? url = Environment.GetEnvironmentVariable("FINEAGE_DATABASE_URL");
            if (string.IsNullOrWhiteSpace(url))
                url = AccountStoreFactory.DefaultPostgresUrl;
            try
            {
                using var conn = new NpgsqlConnection(url);
                conn.Open();
                return url;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw Xunit.Sdk.SkipException.ForSkip(
                    "PostgreSQL is not reachable. Start `docker compose up -d postgres` or set FINEAGE_DATABASE_URL.");
            }
        }
    }
}

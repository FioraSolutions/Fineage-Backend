using Fineage.Accounts;
using Fineage.Game;
using Fineage.Testing.Postgres;
using Xunit;

using Fineage.Net.Host;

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
/// </summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class SnapshotImportBootTests
{
    [Fact]
    public void Deleting_the_last_character_removes_it_from_the_snapshot_and_survives_a_restart()
    {
        using var db = PostgresTestSchema.Create();
        string account = "last" + db.Suffix;
        string name = "Last" + db.Suffix;
        int characterId;

        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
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

        using (var reopened = db.OpenStore())
            Assert.Null(reopened.FindById(account, characterId));
        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));
        Assert.False(db.SnapshotMentions(name));
    }

    [Fact]
    public void A_snapshot_that_still_names_a_deleted_character_cannot_resurrect_it()
    {
        // The flag is the second guarantee, and this test needs the snapshot to lie: the import already ran, so it must
        // never be consulted again, even if some stale writer puts the deleted character back into it.
        using var db = PostgresTestSchema.Create();
        string account = "flag" + db.Suffix;
        string name = "Flag" + db.Suffix;

        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, name, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            Assert.True(service.Delete(account, characterId: created.Value!.Id).Ok);
        }

        Assert.False(db.SnapshotMentions(name));
        Assert.True(ImportFlagSet(db));

        // A crashed or lagging writer leaves a snapshot that still has the character. Without the flag this is exactly
        // the input that used to bring it back.
        WriteSnapshotNaming(db, account, name);
        Assert.True(db.SnapshotMentions(name));

        using (var reopened = db.OpenStore())
            Assert.Null(reopened.FindByName(account, name));
        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));
    }

    [Fact]
    public void A_database_that_only_has_a_snapshot_imports_it_once_and_remembers()
    {
        // A legacy database: characters live only in store_snapshot, the normalized tables are empty, no flag yet.
        using var db = LegacyOnly(PostgresTestSchema.Create());
        string account = "legacy" + db.Suffix;
        string name = "Legacy" + db.Suffix;
        WriteSnapshotNaming(db, account, name);

        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));
        Assert.False(ImportFlagSet(db));

        using (var store = db.OpenStore())
        {
            var imported = Assert.Single(store.ListAllCharacters(), c => c.Account == account);
            Assert.Equal(name, imported.Name);
        }

        Assert.Equal(1L, db.ScalarLong("SELECT count(*) FROM characters"));
        Assert.True(ImportFlagSet(db));

        // The import is one-time: a second open must not re-run it. Deleting now is final.
        using (var store = db.OpenStore())
        {
            var character = store.FindByName(account, name);
            Assert.NotNull(character);
            Assert.True(store.TryHardDelete(account, character!.Id));
        }

        using (var reopened = db.OpenStore())
            Assert.Null(reopened.FindByName(account, name));
        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters"));
    }
    /// <summary>
    /// Clears the schema down to a database that predates the normalized tables: no rows, no import flag, so a
    /// character can only come from <c>store_snapshot</c>.
    /// </summary>
    static PostgresTestSchema LegacyOnly(PostgresTestSchema db)
    {
        // Create() hands over an empty schema; the tables exist only after a store has applied the migrations.
        using (db.OpenStore())
        {
        }

        db.Execute(
            """
            DELETE FROM character_deleted;
            DELETE FROM character_items;
            DELETE FROM characters;
            DELETE FROM accounts;
            DELETE FROM store_snapshot;
            DELETE FROM store_meta
            WHERE key IN ('snapshot_imported', 'next_character_id', 'next_item_object_id', 'next_clan_id');
            """);
        return db;
    }

    static bool ImportFlagSet(PostgresTestSchema db) =>
        db.ScalarLong("SELECT count(*) FROM store_meta WHERE key = 'snapshot_imported'") > 0;

    /// <summary>
    /// Writes <c>store_snapshot</c> holding one account and one character, as a legacy database or a lagging writer
    /// would, without touching the normalized tables.
    /// </summary>
    static void WriteSnapshotNaming(PostgresTestSchema db, string account, string characterName)
    {
        var memory = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, memory.TryAddAccount(account, "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, memory.TryAddCharacter(
            account, characterName, 0, 0, 0, out _, items: [new StoredItem(57, 1, -1, 0, 100_001)]));

        db.Execute(
            "INSERT INTO store_snapshot (id, version, payload) VALUES (1, 1, @payload::jsonb) " +
            "ON CONFLICT (id) DO UPDATE SET payload = EXCLUDED.payload",
            ("payload", memory.ExportSnapshot()));
    }
}

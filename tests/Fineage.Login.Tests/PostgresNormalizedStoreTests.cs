using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Login.Tests;

/// <summary>
/// The normalized account store against real PostgreSQL. Every test owns a throwaway schema
/// (<see cref="PostgresTestSchema"/>); nothing here reads or writes the database a server runs on.
/// </summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public class PostgresNormalizedStoreTests
{
    [Fact]
    public void Login_create_never_reuses_item_ids_a_second_process_reserved()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgblk" + suffix;
        using var zoneStore = db.OpenStore();
        using var loginStore = db.OpenStore();
        var zoneIds = new ItemObjectIdAllocator(zoneStore.ReserveItemObjectIds, blockSize: 64);
        var zoneTaken = Enumerable.Range(0, 100).Select(_ => zoneIds.Next()).ToHashSet();

        var service = new LoginService(loginStore, new ZoneTicketStore(loginStore, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(loginStore), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register(account, "secretsecret1").Ok);
        var created = service.CreateHuman(account, "Z" + suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        Assert.NotEmpty(created.Value!.Items!);
        Assert.DoesNotContain(created.Value.Items!, i => zoneTaken.Contains(i.ObjectId));
        Assert.DoesNotContain(Enumerable.Range(0, 100).Select(_ => zoneIds.Next()), id => created.Value.Items!.Any(i => i.ObjectId == id));
    }

    /// <summary>
    /// The allocator must be monotonic: every id handed out above the highest one ever issued, including ids whose
    /// rows no longer exist. A reopened store that trusted only <c>MAX(object_id)</c> over live rows would rewind
    /// behind closed items and hand a live item an id an old ledger entry or mail attachment still names.
    /// </summary>
    [Fact]
    public void Create_after_reopen_keeps_item_object_ids_above_the_high_water_mark()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgoid" + suffix;
        int firstCharacterId;
        IReadOnlyList<StoredItem> firstItems;
        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, "A" + suffix, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            firstCharacterId = created.Value!.Id;
            firstItems = created.Value.Items!;
            Assert.NotEmpty(firstItems);
        }

        int highestIssued = firstItems.Max(item => item.ObjectId);

        // Closing the first character removes its item rows, so MAX(object_id) over the table falls back to nothing.
        // This is the state that made a row-derived counter rewind: the durable high-water mark has to outlive it.
        using (var store = db.OpenStore())
            Assert.True(store.TryHardDelete(account, firstCharacterId));
        Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM character_items"));

        // A lagging store_meta mimics a stale store_snapshot allocator after durable items already landed in SQL.
        db.Execute(
            $"UPDATE store_meta SET value_bigint = {PlayerInventory.FirstObjectId} WHERE key = 'next_item_object_id'");

        using var reopened = db.OpenStore();
        var service2 = new LoginService(reopened, new ZoneTicketStore(reopened, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(reopened), LoginServiceDependencies.Create(TimeProvider.System));
        var created2 = service2.CreateHuman(account, "B" + suffix, HumanClasses.Fighter);
        Assert.True(created2.Ok, created2.Message);
        IReadOnlyList<StoredItem> secondItems = created2.Value!.Items!;
        Assert.NotEmpty(secondItems);

        // The whole point: nothing is reissued below the highest id the database ever handed out, even though the
        // rows that used it are gone and store_meta was rewound.
        int lowestReissued = secondItems.Min(item => item.ObjectId);
        Assert.True(
            lowestReissued > highestIssued,
            $"reopened store issued {lowestReissued} below the high-water mark {highestIssued}");

        // And the counter it now keeps is the high-water mark, not a value derived from the surviving rows.
        long nextItemObjectId = db.ScalarLong("SELECT value_bigint FROM store_meta WHERE key = 'next_item_object_id'");
        Assert.True(
            nextItemObjectId > highestIssued,
            $"the stored next item id {nextItemObjectId} fell back to (or below) the high-water mark {highestIssued}");

        // No duplicates among what actually exists, and this test's two characters are the whole population.
        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*), COUNT(DISTINCT object_id) FROM character_items";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(reader.GetInt64(0), reader.GetInt64(1));
        Assert.Equal(secondItems.Count, reader.GetInt64(0));
    }

    [Fact]
    public void Create_presence_and_items_land_in_normalized_tables()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgnorm" + suffix;
        string charName = "Pg" + suffix;

        using var store = db.OpenStore();
        var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        var registered = service.Register(account, "secretsecret1");
        Assert.True(registered.Ok, registered.Message);
        var created = service.CreateHuman(account, charName, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        int characterId = created.Value!.Id;
        int swordOid = created.Value.Items!.Single(item => item.ItemId == 2369).ObjectId;

        Assert.True(AccountSessionLeaseTestKit.SavePresence(store, account, characterId, 100, 200, 300, DateTimeOffset.UtcNow));

        using var conn = db.OpenConnection();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT x, y, z, has_position FROM characters WHERE id = @id";
            cmd.Parameters.AddWithValue("id", characterId);
            using var reader = cmd.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(100, reader.GetInt32(0));
            Assert.Equal(200, reader.GetInt32(1));
            Assert.Equal(300, reader.GetInt32(2));
            Assert.True(reader.GetBoolean(3));
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                """
                SELECT object_id, loc, loc_data FROM character_items
                WHERE character_id = @id AND item_id = 2369
                """;
            cmd.Parameters.AddWithValue("id", characterId);
            using var reader = cmd.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(swordOid, reader.GetInt64(0));
            Assert.Equal("paperdoll", reader.GetString(1));
            Assert.Equal(7, reader.GetInt32(2));
        }

        // Presence hot-path must not wipe items.
        Assert.True(AccountSessionLeaseTestKit.SavePresence(store, account, characterId, 101, 201, 301, null));
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM character_items WHERE character_id = @id";
            cmd.Parameters.AddWithValue("id", characterId);
            Assert.True(Convert.ToInt64(cmd.ExecuteScalar()) >= 5);
        }
    }

    [Fact]
    public void FindById_reads_normalized_pg_as_source_of_truth_over_stale_memory()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgcross" + suffix;
        string charName = "Xc" + suffix;

        using var store = db.OpenStore();
        var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register(account, "secretsecret1").Ok);
        var created = service.CreateHuman(account, charName, HumanClasses.Mystic);
        Assert.True(created.Ok, created.Message);
        int characterId = created.Value!.Id;

        // Mutate durable race without touching in-memory mirror (Zone lag scenario).
        db.Execute($"UPDATE characters SET race = 1 WHERE id = {characterId}");

        var row = store.FindById(account, characterId);
        Assert.NotNull(row);
        Assert.Equal(1, row!.Race);
        Assert.Equal(HumanClasses.Mystic, row.ClassId);
        Assert.True(row.Items is { Count: > 0 });
    }

    [Fact]
    public void Create_seeds_initial_shortcuts_with_tutorial_guide_object_id()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pginit" + suffix;
        using var store = db.OpenStore();
        var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register(account, "secretsecret1").Ok);
        var created = service.CreateHuman(account, "Ini" + suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);

        var guide = Assert.Single(created.Value!.Items!, i => i.ItemId == 5588);
        var sit = Assert.Single(created.Value.Shortcuts!, s => s.Type == StoredShortcut.TypeAction && s.Id == 0);
        Assert.Equal(10, sit.Slot);
        var guideShortcut = Assert.Single(created.Value.Shortcuts!, s => s.Slot == 11);
        Assert.Equal(guide.ObjectId, guideShortcut.Id);
        Assert.Equal(5588, guideShortcut.Level);

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT shortcut_id, level FROM character_shortcuts WHERE character_id = @id AND slot = 11 AND page = 0";
        cmd.Parameters.AddWithValue("id", created.Value.Id);
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(guide.ObjectId, reader.GetInt32(0));
        Assert.Equal(5588, reader.GetInt32(1));
    }

    [Fact]
    public void Shortcuts_land_in_character_shortcuts_and_reload()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgbar" + suffix;
        int characterId;
        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, "Bar" + suffix, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            characterId = created.Value!.Id;
            Assert.True(store.TryReplaceShortcuts(account, characterId, default, [
                new StoredShortcut(0, 0, StoredShortcut.TypeSkill, 3, 1),
                new StoredShortcut(2, 1, StoredShortcut.TypeAction, 2, 0)
            ]));
        }

        using (var conn = db.OpenConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM character_shortcuts WHERE character_id = @id";
            cmd.Parameters.AddWithValue("id", characterId);
            Assert.Equal(2L, (long)cmd.ExecuteScalar()!);
        }

        using var reopened = db.OpenStore();
        var rows = reopened.FindById(account, characterId)!.Shortcuts!;
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, s => s.WorldSlot == 14 && s.Type == StoredShortcut.TypeAction);
    }

    [Fact]
    public void Auto_shots_land_in_character_auto_shots_and_reload()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgas" + suffix;
        int characterId;
        const int soulshot = 1835;
        const int spiritshot = 2509;
        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, "As" + suffix, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            characterId = created.Value!.Id;
            Assert.True(store.TryReplaceAutoShots(account, characterId, default, [soulshot, spiritshot]));
        }

        using (var conn = db.OpenConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM character_auto_shots WHERE character_id = @id";
            cmd.Parameters.AddWithValue("id", characterId);
            Assert.Equal(2L, (long)cmd.ExecuteScalar()!);
        }

        using var reopened = db.OpenStore();
        var rows = reopened.FindById(account, characterId)!.AutoShotItemIds!;
        Assert.Equal(2, rows.Count);
        Assert.Contains(soulshot, rows);
        Assert.Contains(spiritshot, rows);
    }

    [Fact]
    public void Item_custom_types_roundtrip_through_postgres_inventory()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgct" + suffix;
        int characterId;
        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, "Ct" + suffix, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            characterId = created.Value!.Id;
            Assert.True(store.TryReplaceItems(account, characterId, default, [
                new StoredItem(MonsterRaceProtocol.TicketItemId, 1, -1, EnchantLevel: 15, ObjectId: 880_100, CustomType1: 4,
                    CustomType2: 100)
            ]));
        }

        using var reopened = db.OpenStore();
        var ticket = Assert.Single(reopened.FindById(account, characterId)!.Items!);
        Assert.Equal(MonsterRaceProtocol.TicketItemId, ticket.ItemId);
        Assert.Equal(4, ticket.CustomType1);
        Assert.Equal(100, ticket.CustomType2);
        Assert.Equal(15, ticket.EnchantLevel);
    }

    [Fact]
    public void Open_does_not_reproject_stale_snapshot_over_live_normalized_rows()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgopen" + suffix;
        int characterId;
        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, "Op" + suffix, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            characterId = created.Value!.Id;
            // Simulate Zone hot-path inventory write: SQL rows change, store_snapshot stays stale.
            Assert.True(store.TryReplaceItems(account, characterId, default, [
                new StoredItem(57, 100, EquippedSlot: -1)
            ]));
        }

        using (var conn = db.OpenConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM character_items WHERE character_id = @id";
            cmd.Parameters.AddWithValue("id", characterId);
            Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
        }

        // Re-open must keep the hot-path SQL row (not wipe from the stale JSON backup).
        using var reopened = db.OpenStore();
        var row = reopened.FindById(account, characterId);
        Assert.NotNull(row);
        Assert.NotNull(row!.Items);
        Assert.Single(row.Items!);
        Assert.Equal(57, row.Items![0].ItemId);
        Assert.Equal(100, row.Items[0].Count);
    }

    [Fact]
    public void Login_snapshot_backup_does_not_reproject_over_zone_inventory_rows()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgbak" + suffix;
        using var store = db.OpenStore();
        var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register(account, "secretsecret1").Ok);
        var created = service.CreateHuman(account, "Bk" + suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        int characterId = created.Value!.Id;

        Assert.True(store.TryReplaceItems(account, characterId, default, [
            new StoredItem(57, 42, EquippedSlot: -1)
        ]));

        // Login mutation that still emits AfterSaveSnapshot (friends JSON mirror) must not
        // UpsertFromSnapshot and wipe the Zone hot-path inventory SoT.
        Assert.True(store.TryReplaceFriends(account, characterId, default, []));

        var row = store.FindById(account, characterId);
        Assert.NotNull(row);
        Assert.Single(row!.Items!);
        Assert.Equal(57, row.Items![0].ItemId);
        Assert.Equal(42, row.Items[0].Count);
    }

    [Fact]
    public void Hard_delete_removes_character_rows_from_sql()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgdel" + suffix;
        int characterId;
        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, "Dl" + suffix, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            characterId = created.Value!.Id;
            Assert.True(store.TryReplaceShortcuts(account, characterId, default, [
                new StoredShortcut(0, 0, StoredShortcut.TypeItem, 57, 1)
            ]));
            Assert.True(store.SavePet(new StoredPet(
                characterId * 10 + 1, characterId, 12077, "Wolf", 1, 0, 100, 100, 10, [])));

            var deleted = service.Delete(account, characterId: characterId);
            Assert.True(deleted.Ok, deleted.Message);
            Assert.True(deleted.Value!.HardDeleted);
            Assert.Null(store.FindById(account, characterId));

            Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM characters WHERE id = @id", ("id", characterId)));
            Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM character_items WHERE character_id = @id", ("id", characterId)));
            Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM character_shortcuts WHERE character_id = @id", ("id", characterId)));
            Assert.Equal(0L, db.ScalarLong("SELECT count(*) FROM pets WHERE owner_character_id = @id", ("id", characterId)));
        }

        // A reopen must not resurrect the row from a stale snapshot backup.
        using var reopened = db.OpenStore();
        Assert.Null(reopened.FindById(account, characterId));
    }

    /// <summary>
    /// The outbox row is written with the delete and survives it, the delete refuses while a live session holds the
    /// character, and closing the event writes the ledger rows, its key and the mark in one transaction.
    /// </summary>
    [Fact]
    public void Delete_writes_the_outbox_and_refuses_a_character_in_a_live_session()
    {
        using var db = PostgresTestSchema.Create();

        string suffix = Guid.NewGuid().ToString("n")[..8];
        string account = "pgdel" + suffix;
        using var store = db.OpenStore();
        var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register(account, "secretsecret1").Ok);
        var created = service.CreateHuman(account, "D" + suffix, HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        int characterId = created.Value!.Id;

        // A live session holds the character: the delete is refused and nothing is removed or queued.
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, account, characterId);
        Assert.False(store.TryHardDelete(account, characterId));
        Assert.NotNull(store.FindById(account, characterId));
        // Scoped to this character: the database is shared with other runs.
        Assert.DoesNotContain(store.ListCharacterDeletedEvents(), e => e.CharacterId == characterId);

        // End the session and delete: the outbox event is written in the delete transaction and outlives the row.
        Assert.True(store.TryReleaseAccountSessionLease(account, characterId, fence));
        Assert.True(store.TryHardDelete(account, characterId));
        CharacterDeletedEvent deleted = Assert.Single(
            store.ListCharacterDeletedEvents(), e => e.CharacterId == characterId);
        Assert.Equal(characterId, deleted.CharacterId);

        // No FK cascade: the evidence of an owed closure has to survive the delete it records.
        Assert.Equal(1L, db.ScalarLong(
            "SELECT count(*) FROM character_deleted WHERE event_id = @event AND character_id = @id",
            ("event", deleted.EventId),
            ("id", characterId)));

        // Closing it records the row and the mark together; the rows are what the journal handed over.
        long position = db.ScalarLong("SELECT coalesce(max(position), 0) + 1 FROM economy_ledger");

        long tick = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var closing = new Fineage.Game.Economy.LedgerEntry(
            position,
            new Fineage.Game.Economy.LedgerTransaction(
                new Fineage.Game.Economy.LedgerTxId(tick, 1),
                Fineage.Game.Economy.LedgerTxKind.OwnerDeleted,
                0,
                characterId,
                0,
                [
                    new Fineage.Game.Economy.LedgerPosting(
                        new Fineage.Game.Economy.LedgerAccount(
                            Fineage.Game.Economy.LedgerOwnerKind.Character,
                            characterId,
                            Fineage.Game.Economy.LedgerContainer.Inventory),
                        57,
                        -1),
                    new Fineage.Game.Economy.LedgerPosting(
                        Fineage.Game.Economy.LedgerAccount.Of(Fineage.Game.Economy.SystemAccount.Destroyed),
                        57,
                        1)
                ]),
            new string('0', 64));
        Assert.Equal(1, store.CommitCharacterDeletedClosures([closing], [deleted]));
        Assert.DoesNotContain(store.ListCharacterDeletedEvents(), e => e.EventId == deleted.EventId);

        Assert.Equal(1L, db.ScalarLong(
            "SELECT count(*) FROM economy_ledger WHERE position = @position", ("position", position)));
    }
}

using Fineage.Accounts;
using Fineage.Game;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// SQL-first item container replaces: serialization, allocator safety, fence checks, and single-transaction durability.
/// </summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresItemReplacePipelineTests
{
    [Fact]
    public void Sql_fence_rejection_leaves_memory_and_allocator_unchanged()
    {
        using var db = PostgresTestSchema.Create();

        string account = "pipe" + db.Suffix;
        int characterId;
        AccountSessionFence staleFence;
        int allocatorBefore;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "P" + db.Suffix, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
            characterId = created!.Id;
            staleFence = AccountSessionLeaseTestKit.AcquireLease(store, account, characterId);
            allocatorBefore = store.NextItemObjectId;
            int starterCount = store.FindById(account, characterId)!.Items!.Count;

            db.Execute(
                $"UPDATE characters SET session_generation = session_generation + 1 WHERE id = {characterId}");

            Assert.False(store.TryReplaceItems(account, characterId, staleFence, [
                new StoredItem(57, 9, EquippedSlot: -1)
            ]));

            var row = store.FindById(account, characterId);
            Assert.NotNull(row);
            Assert.Equal(starterCount, row!.Items!.Count);
            Assert.Equal(allocatorBefore, store.NextItemObjectId);
            int reserved = store.ReserveItemObjectIds(1);
            Assert.Equal(allocatorBefore, reserved);
        }
    }

    [Fact]
    public void Assigned_object_ids_persist_store_meta_in_the_same_transaction_as_items()
    {
        using var db = PostgresTestSchema.Create();

        string account = "pipemeta" + db.Suffix;
        int characterId;
        long metaBefore;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "M" + db.Suffix, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
            characterId = created!.Id;
            metaBefore = db.ScalarLong("SELECT value_bigint FROM store_meta WHERE key = 'next_item_object_id'");

            Assert.True(store.TryReplaceItems(account, characterId, default, [
                new StoredItem(57, 3, EquippedSlot: -1)
            ]));
        }

        long metaAfter = db.ScalarLong("SELECT value_bigint FROM store_meta WHERE key = 'next_item_object_id'");
        Assert.True(metaAfter > metaBefore);
        Assert.Equal(1L, db.ScalarLong(
            "SELECT count(*) FROM character_items WHERE character_id = @id AND item_id = 57",
            ("id", characterId)));
    }

    [Fact]
    public void Warehouse_and_freight_roundtrip_through_postgres_after_reopen()
    {
        using var db = PostgresTestSchema.Create();

        string account = "pipewh" + db.Suffix;
        int characterId;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "W" + db.Suffix, HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
            characterId = created!.Id;
            Assert.True(store.TryReplaceWarehouse(account, characterId, default, [
                new StoredItem(57, 50, EquippedSlot: -1, ObjectId: 910_001)
            ]));
            Assert.True(store.TryReplaceFreight(account, characterId, default, [
                new StoredItem(57, 7, EquippedSlot: -1, ObjectId: 910_002, CustomType1: 2, CustomType2: 9)
            ]));
        }

        using var reopened = db.OpenStore();
        var row = reopened.FindById(account, characterId);
        Assert.NotNull(row);
        var wh = Assert.Single(row!.Warehouse!);
        Assert.Equal(910_001, wh.ObjectId);
        Assert.Equal(50, wh.Count);
        var fr = Assert.Single(row.Freight!);
        Assert.Equal(910_002, fr.ObjectId);
        Assert.Equal(2, fr.CustomType1);
        Assert.Equal(9, fr.CustomType2);
    }
}
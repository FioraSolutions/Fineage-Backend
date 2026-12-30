using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>#1574: pet bag rows commit with owner inventory and ledger in one transaction.</summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PetEconomyAtomicityTests
{
    const int WolfCollar = 2375, WolfNpc = 12077, WolfFood = 2515;

    [Fact]
    public void Pet_bag_and_owner_inventory_commit_atomically()
    {
        using var db = PostgresTestSchema.Create();
        string account = "peteco" + db.Suffix;
        int charId;
        const int collarOid = 930_001, foodOid = 930_002;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "E", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items:
                [
                    new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid),
                    new StoredItem(WolfFood, 5, -1, ObjectId: foodOid),
                ]));
            charId = ch!.Id;
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500, [])));
            store.CommitEconomy(
                [],
                [new EconomyBagWrite(account, charId)
                {
                    Inventory =
                    [
                        new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid),
                        new StoredItem(WolfFood, 3, -1, ObjectId: foodOid),
                    ],
                }],
                null,
                [new EconomyPetBagWrite(account, charId, collarOid)
                {
                    Items = [new StoredItem(WolfFood, 2, -1, 0, foodOid)],
                }]);
        }

        using (var reload = db.OpenStoreAsZoneRole())
        {
            var bag = reload.FindById(account, charId)!.Items!;
            Assert.Equal(3, Assert.Single(bag, i => i.ItemId == WolfFood).Count);
            var pet = reload.FindPet(collarOid);
            Assert.Equal(2, Assert.Single(pet!.Items, i => i.ItemId == WolfFood).Count);
        }
    }

    [Fact]
    public void Failed_pet_bag_write_rolls_back_owner_inventory_in_the_same_transaction()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petrb" + db.Suffix;
        int charId;
        const int collarOid = 931_001;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "R", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(57, 10, -1, ObjectId: 931_010)]));
            charId = ch!.Id;
        }

        using (var store = db.OpenStore())
        {
            Assert.ThrowsAny<Exception>(() => store.CommitEconomy(
                [],
                [new EconomyBagWrite(account, charId)
                {
                    Inventory = [new StoredItem(57, 99, -1, ObjectId: 931_010)],
                }],
                null,
                [new EconomyPetBagWrite(account, charId, collarOid)
                {
                    Items = [new StoredItem(57, 1, -1, ObjectId: 0)],
                }]));
            Assert.Equal(10, store.FindById(account, charId)!.Items!.Single().Count);
            Assert.Null(store.FindPet(collarOid));
        }
    }

    [Fact]
    public void SavePet_vitals_do_not_overwrite_items_committed_by_economy()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petvit" + db.Suffix;
        int charId;
        const int collarOid = 932_001, bagOid = 932_002;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "V", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            charId = ch!.Id;
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "A", 20, 0, 100, 100, 500, [])));
            store.CommitEconomy(
                [],
                [],
                null,
                [new EconomyPetBagWrite(account, charId, collarOid)
                {
                    Items = [new StoredItem(WolfFood, 4, -1, 0, bagOid)],
                }]);
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "B", 21, 50, 90, 90, 400,
                [new StoredItem(WolfFood, 99, -1, 0, bagOid)])));
            var pet = store.FindPet(collarOid);
            Assert.Equal("B", pet!.Name);
            Assert.Equal(21, pet.Level);
            Assert.Equal(4, Assert.Single(pet.Items, i => i.ItemId == WolfFood).Count);
        }
    }

    [Fact]
    public void Pet_bag_commit_updates_owner_character_id_for_traded_collar()
    {
        using var db = PostgresTestSchema.Create();
        string a1 = "peta" + db.Suffix, a2 = "petb" + db.Suffix;
        int id1, id2;
        const int collarOid = 933_001;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(a1, "h", "s", 1, null));
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(a2, "h", "s", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(a1, "One", 0, 0, 0, out var c1));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(a2, "Two", 0, 0, 0, out var c2));
            id1 = c1!.Id;
            id2 = c2!.Id;
            Assert.True(store.SavePet(new StoredPet(collarOid, id1, WolfNpc, "", 15, 0, 100, 100, 500, [])));
            store.CommitEconomy(
                [],
                [],
                null,
                [new EconomyPetBagWrite(a2, id2, collarOid)
                {
                    Items = [new StoredItem(WolfFood, 1, -1, 0, 933_010)],
                }]);
            var pet = store.FindPet(collarOid);
            Assert.Equal(id2, pet!.OwnerCharacterId);
            Assert.Single(pet.Items);
        }
    }

    [Fact]
    public void Delete_pet_row_commits_with_owner_inventory()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petdel" + db.Suffix;
        int charId;
        const int collarOid = 934_001;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "D", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            charId = ch!.Id;
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500,
                [new StoredItem(WolfFood, 2, -1, 0, 934_002)])));
            store.CommitEconomy(
                [],
                [new EconomyBagWrite(account, charId)
                {
                    Inventory =
                    [
                        new StoredItem(WolfFood, 2, -1, ObjectId: 934_002),
                    ],
                }],
                null,
                [new EconomyPetBagWrite(account, charId, collarOid) { DeletePetRow = true }]);
            Assert.Null(store.FindPet(collarOid));
            Assert.Single(store.FindById(account, charId)!.Items!);
        }
    }
}
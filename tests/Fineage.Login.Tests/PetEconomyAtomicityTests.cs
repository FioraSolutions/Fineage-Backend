using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Testing.Postgres;
using Npgsql;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>#1574: pet bag rows commit with owner inventory and ledger in one transaction.</summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PetEconomyAtomicityTests
{
    const int WolfCollar = 2375, WolfNpc = 12077, WolfFood = 2515;

    static EconomyPetBagWrite PetWrite(string account, int charId, StoredPet row) =>
        new(account, charId, row.ControlObjectId) { UpsertRow = row, Items = row.Items };

    static void CommitPetRow(IAccountStore store, string account, int charId, StoredPet row) =>
        store.CommitEconomy([], [], null, [PetWrite(account, charId, row)]);

    [Fact]
    public void Pet_bag_and_owner_inventory_commit_atomically()
    {
        using var db = PostgresTestSchema.Create();
        string account = "peteco" + db.Suffix;
        int charId;
        const int collarOid = 930_001, foodOid = 930_002, petFoodOid = 930_003;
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
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500, []));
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
                [PetWrite(account, charId, new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500,
                    [new StoredItem(WolfFood, 2, -1, 0, petFoodOid)]))]);
        }

        using (var reload = db.OpenStoreAsZoneRole())
        {
            var bag = reload.FindById(account, charId)!.Items!;
            Assert.Equal(3, Assert.Single(bag, i => i.ItemId == WolfFood).Count);
            var pet = reload.FindPet(collarOid);
            Assert.Equal(2, Assert.Single(pet!.Items, i => i.ItemId == WolfFood).Count);
            Assert.Equal(petFoodOid, pet.Items[0].ObjectId);
            Assert.NotEqual(foodOid, pet.Items[0].ObjectId);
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
                [PetWrite(account, charId, new StoredPet(collarOid, charId, 0, "", 20, 0, 100, 100, 500,
                    [new StoredItem(57, 1, -1, ObjectId: 931_011)]))]));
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
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "A", 20, 0, 100, 100, 500, []));
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "A", 20, 0, 100, 100, 500,
                    [new StoredItem(WolfFood, 4, -1, 0, bagOid)]));
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "B", 21, 50, 90, 90, 400,
                [new StoredItem(WolfFood, 99, -1, 0, bagOid)])));
            var pet = store.FindPet(collarOid);
            Assert.Equal("B", pet!.Name);
            Assert.Equal(21, pet.Level);
            Assert.Equal(4, Assert.Single(pet.Items, i => i.ItemId == WolfFood).Count);
        }
    }

    [Fact]
    public void SavePet_does_not_insert_missing_row_or_resurrect_deleted_pet()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petnos" + db.Suffix;
        int charId;
        const int collarOid = 932_500;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "N", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            charId = ch!.Id;
            Assert.False(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "X", 20, 0, 100, 100, 500, [])));
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500, []));
            store.CommitEconomy([], [], null,
                [new EconomyPetBagWrite(account, charId, collarOid) { DeletePetRow = true }]);
            Assert.Null(store.FindPet(collarOid));
            Assert.False(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "Ghost", 1, 0, 1, 1, 1, [])));
            Assert.Null(store.FindPet(collarOid));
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
            CommitPetRow(store, a1, id1, new StoredPet(collarOid, id1, WolfNpc, "", 15, 0, 100, 100, 500, []));
            CommitPetRow(store, a2, id2, new StoredPet(collarOid, id2, WolfNpc, "", 15, 0, 100, 100, 500,
                [new StoredItem(WolfFood, 1, -1, 0, 933_010)]));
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
            CommitPetRow(store, account, charId, new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500,
                [new StoredItem(WolfFood, 2, -1, 0, 934_002)]));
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

    [Fact]
    public void Duplication_check_sql_finds_shared_object_id_with_web_json_casing()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petdup" + db.Suffix;
        int charId;
        const int collarOid = 935_001, dupOid = 935_777;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "Dup", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items:
                [
                    new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid),
                    new StoredItem(WolfFood, 1, -1, ObjectId: dupOid),
                ]));
            charId = ch!.Id;
            var dupRow = new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500,
                [new StoredItem(WolfFood, 1, -1, 0, dupOid)]);
            CommitPetRow(store, account, charId, dupRow);
        }

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT ci.object_id
            FROM character_items ci
            JOIN pets p ON TRUE
            JOIN LATERAL jsonb_array_elements(p.items) AS pet_row ON TRUE
            JOIN LATERAL (
                SELECT (pet_row ->> 'objectId')::bigint AS object_id
            ) pet ON pet.object_id = ci.object_id
            WHERE ci.object_id = @oid
            """;
        cmd.Parameters.AddWithValue("oid", dupOid);
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(dupOid, reader.GetInt64(0));
        Assert.False(reader.Read());

        // Proof persisted JSON uses web casing (regression guard for the duplication query).
        using var itemsCmd = conn.CreateCommand();
        itemsCmd.CommandText = "SELECT items::text FROM pets WHERE control_object_id = @id";
        itemsCmd.Parameters.AddWithValue("id", collarOid);
        string itemsJson = (string)itemsCmd.ExecuteScalar()!;
        Assert.Contains("\"objectId\"", itemsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"ObjectId\"", itemsJson, StringComparison.Ordinal);
    }
}
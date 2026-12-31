using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Testing;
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

    static string LoadDuplicationCheckSql()
    {
        string sqlPath = Path.Combine(RepoPaths.Root, "docs", "sql", "pet-item-duplication-check.sql");
        return string.Join(
            Environment.NewLine,
            File.ReadAllLines(sqlPath).Where(static line =>
            {
                string trimmed = line.TrimStart();
                return trimmed.Length > 0 && !trimmed.StartsWith('#') && !trimmed.StartsWith("--");
            }));
    }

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
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "X", 20, 0, 100, 100, 500, [])));
            Assert.Null(store.FindPet(collarOid));
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500, []));
            store.CommitEconomy([], [], null,
                [new EconomyPetBagWrite(account, charId, collarOid) { DeletePetRow = true }]);
            Assert.Null(store.FindPet(collarOid));
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "Ghost", 1, 0, 1, 1, 1, [])));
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
    public void Retry_pet_bag_commit_does_not_regress_vitals_saved_while_batch_was_pending()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petlvl" + db.Suffix;
        int charId;
        const int collarOid = 936_001, foodOid = 936_002;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "L", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            charId = ch!.Id;
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "A", 20, 0, 100, 100, 500, []));
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "B", 25, 999, 90, 90, 400, [])));
            CommitPetRow(store, account, charId, new StoredPet(collarOid, charId, WolfNpc, "Stale", 20, 0, 100, 100, 500,
                [new StoredItem(WolfFood, 3, -1, 0, foodOid)]));
            var pet = store.FindPet(collarOid);
            Assert.Equal(25, pet!.Level);
            Assert.Equal(999, pet.Exp);
            Assert.Equal("B", pet.Name);
            Assert.Equal(3, Assert.Single(pet.Items, i => i.ItemId == WolfFood).Count);
        }
    }

    [Fact]
    public void SavePet_updates_existing_row_after_economy_created_pet()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petup" + db.Suffix;
        int charId;
        const int collarOid = 936_100;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "U", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            charId = ch!.Id;
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500, []));
        }

        using (var reload = db.OpenStoreAsZoneRole())
        {
            Assert.True(reload.SavePet(new StoredPet(collarOid, charId, WolfNpc, "AfterRestart", 22, 50, 80, 80, 450, [])));
            var pet = reload.FindPet(collarOid);
            Assert.Equal("AfterRestart", pet!.Name);
            Assert.Equal(22, pet.Level);
            Assert.Equal(50, pet.Exp);
            Assert.Empty(pet.Items);
        }
    }

    [Fact]
    public void Stale_session_fence_rejects_pet_economy_commit()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petfence" + db.Suffix;
        int charId;
        const int collarOid = 937_001;
        AccountSessionFence staleFence;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "F", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            charId = ch!.Id;
            staleFence = AccountSessionLeaseTestKit.AcquireLease(store, account, charId);
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500, []));
            db.Execute($"UPDATE characters SET session_generation = session_generation + 1 WHERE id = {charId}");
            var write = new EconomyPetBagWrite(account, charId, collarOid)
            {
                SessionFence = staleFence,
                UpsertRow = new StoredPet(collarOid, charId, WolfNpc, "", 20, 0, 100, 100, 500,
                    [new StoredItem(WolfFood, 1, -1, 0, 937_010)]),
            };
            Assert.ThrowsAny<Exception>(() => store.CommitEconomy([], [], null, [write]));
            Assert.Empty(store.FindPet(collarOid)!.Items);
        }
    }

    [Fact]
    public void ReplaceFullPetRow_commits_npc_and_bag_without_separate_SavePet()
    {
        const int striderNpc = 12526;
        using var db = PostgresTestSchema.Create();
        string account = "petevo" + db.Suffix;
        int charId;
        const int collarOid = 938_200, bagOid = 938_201;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "Evo", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 55,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            charId = ch!.Id;
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "Wolf", 55, 1000, 100, 100, 500, []));
            store.CommitEconomy([], [], null,
            [
                new EconomyPetBagWrite(account, charId, collarOid)
                {
                    ReplaceFullPetRow = true,
                    UpsertRow = new StoredPet(collarOid, charId, striderNpc, "Strider", 55, 1000, 90, 90, 400,
                        [new StoredItem(WolfFood, 3, -1, 0, bagOid)]),
                },
            ]);
            var pet = store.FindPet(collarOid);
            Assert.Equal(striderNpc, pet!.NpcId);
            Assert.Equal(3, Assert.Single(pet.Items, i => i.ItemId == WolfFood).Count);
        }
    }

    [Fact]
    public void SavePet_lands_after_economy_insert_when_row_was_missing()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petpost" + db.Suffix;
        int charId;
        const int collarOid = 938_050;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account, "P", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            charId = ch!.Id;
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "Early", 5, 0, 1, 1, 1, [])));
            Assert.Null(store.FindPet(collarOid));
            CommitPetRow(store, account, charId,
                new StoredPet(collarOid, charId, WolfNpc, "Created", 20, 100, 100, 100, 500, []));
            Assert.True(store.SavePet(new StoredPet(collarOid, charId, WolfNpc, "After", 22, 200, 90, 90, 450, [])));
            var pet = store.FindPet(collarOid);
            Assert.Equal("After", pet!.Name);
            Assert.Equal(22, pet.Level);
            Assert.Equal(200, pet.Exp);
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

        string sql = LoadDuplicationCheckSql();
        using var conn = db.OpenConnection();
        long sqlObjectId = -1;
        int sqlCharId = -1, sqlItemId = -1, sqlCharCount = -1, sqlCollarOid = -1, sqlOwnerId = -1;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = sql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                Assert.Equal(6, reader.FieldCount);
                long oid = reader.GetInt64(0);
                if (oid != dupOid)
                    continue;
                sqlObjectId = oid;
                sqlCharId = reader.GetInt32(1);
                sqlItemId = reader.GetInt32(2);
                sqlCharCount = reader.GetInt32(3);
                sqlCollarOid = reader.GetInt32(4);
                sqlOwnerId = reader.GetInt32(5);
                break;
            }
        }

        Assert.Equal(dupOid, sqlObjectId);
        Assert.Equal(charId, sqlCharId);
        Assert.Equal(WolfFood, sqlItemId);
        Assert.Equal(1, sqlCharCount);
        Assert.Equal(collarOid, sqlCollarOid);
        Assert.Equal(charId, sqlOwnerId);

        // Proof persisted JSON uses web casing (regression guard for the duplication query).
        using var itemsCmd = conn.CreateCommand();
        itemsCmd.CommandText = "SELECT items::text FROM pets WHERE control_object_id = @id";
        itemsCmd.Parameters.AddWithValue("id", collarOid);
        string itemsJson = (string)itemsCmd.ExecuteScalar()!;
        Assert.Contains("\"objectId\"", itemsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"ObjectId\"", itemsJson, StringComparison.Ordinal);
    }

    /// <summary>#1601: a failing pet economy write for player A does not block a bag save for unrelated player B.</summary>
    [Fact]
    public void Issue1601_failing_pet_entry_for_player_A_does_not_block_economy_save_for_player_B()
    {
        using var db = PostgresTestSchema.Create();
        string accountA = "peta1" + db.Suffix;
        string accountB = "petb1" + db.Suffix;
        int charA, charB;
        const int collarOid = 939_001;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(accountA, "h", "s", 10_000, null));
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(accountB, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                accountA, "A", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var chA, level: 20,
                items: [new StoredItem(WolfCollar, 1, -1, ObjectId: collarOid)]));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                accountB, "B", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var chB, level: 20,
                items: [new StoredItem(57, 5, -1, ObjectId: 939_010)]));
            charA = chA!.Id;
            charB = chB!.Id;
            CommitPetRow(store, accountA, charA, new StoredPet(collarOid, charA, WolfNpc, "", 20, 0, 100, 100, 500, []));
        }

        Exception? petFailure = null;
        var petTask = Task.Run(() =>
        {
            try
            {
                using var store = db.OpenStore();
                store.CommitEconomy([], [], null,
                [
                    new EconomyPetBagWrite(accountA, charA, collarOid)
                    {
                        UpsertRow = new StoredPet(collarOid, charA, WolfNpc, "", 20, 0, 100, 100, 500,
                            [new StoredItem(WolfFood, 1, -1, 0, 939_099)]),
                        SessionFence = new AccountSessionFence(Guid.NewGuid(), 99_999),
                    },
                ]);
            }
            catch (Exception ex)
            {
                petFailure = ex;
            }
        });

        bool bagSaved = false;
        var bagTask = Task.Run(() =>
        {
            using var store = db.OpenStore();
            store.CommitEconomy(
                [],
                [new EconomyBagWrite(accountB, charB)
                {
                    Inventory = [new StoredItem(57, 8, -1, ObjectId: 939_010)],
                }]);
            bagSaved = true;
        });

        Assert.True(Task.WaitAll([petTask, bagTask], TimeSpan.FromSeconds(30)));
        Assert.NotNull(petFailure);
        Assert.True(bagSaved);
        using (var verify = db.OpenStore())
        {
            Assert.Equal(8, Assert.Single(verify.FindById(accountB, charB)!.Items!, i => i.ItemId == 57).Count);
        }
    }
}
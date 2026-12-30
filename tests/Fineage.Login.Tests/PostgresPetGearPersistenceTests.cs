using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>Pet equipped slots round-trip through PostgreSQL <c>pets.items</c> JSON (#3003).</summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresPetGearPersistenceTests
{
    const int WolfCollarItem = 2375, WolfNpc = 12077, IronCanine = 2505, WolfArmor = 2506;

    [Fact]
    public void Zone_save_pet_persists_equipped_slots_in_postgres()
    {
        using var db = PostgresTestSchema.Create();
        string account = "petgear" + db.Suffix;
        int charId;
        const int collarOid = 920_001, weaponOid = 920_002, armorOid = 920_003;

        using (var login = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "h", "s", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(
                account, "P", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale,
                out var ch, level: 20,
                items: [new StoredItem(WolfCollarItem, 1, EquippedSlot: -1, ObjectId: collarOid)]));
            charId = ch!.Id;
        }

        using (var zone = db.OpenStoreAsZoneRole())
        {
            Assert.True(zone.SavePet(new StoredPet(collarOid, charId, WolfNpc, "Rex", 15, 0, 390, 149, 500, [])));
            zone.CommitEconomy(
                [],
                [],
                null,
                [new EconomyPetBagWrite(account, charId, collarOid)
                {
                    Items =
                    [
                        new StoredItem(IronCanine, 1, (int)PaperdollSlot.RHand, 0, weaponOid),
                        new StoredItem(WolfArmor, 1, (int)PaperdollSlot.Chest, 0, armorOid),
                    ],
                }]);
        }

        using (var reload = db.OpenStoreAsZoneRole())
        {
            var pet = reload.FindPet(collarOid);
            Assert.NotNull(pet);
            Assert.Equal(2, pet!.Items.Count);
            var weapon = Assert.Single(pet.Items, i => i.ItemId == IronCanine);
            var armor = Assert.Single(pet.Items, i => i.ItemId == WolfArmor);
            Assert.Equal((int)PaperdollSlot.RHand, weapon.EquippedSlot);
            Assert.Equal((int)PaperdollSlot.Chest, armor.EquippedSlot);
            Assert.Equal(weaponOid, weapon.ObjectId);
        }
    }
}
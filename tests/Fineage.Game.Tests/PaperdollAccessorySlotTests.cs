using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Mobius CT0 Interlude paperdoll indexes 0..16 (Face 14, Hair 15, Hair2 16) and hair-slot equip rules.
/// Client follow-up: FioraSolutions/Fineage#2636.
/// </summary>
public sealed class PaperdollAccessorySlotTests
{
    const int PartyMask = 5808;
    const int CatEars = 6843;
    const int LordCrown = 6841;
    const int SantaHat = 7836;

    [Theory]
    [InlineData(BodySlot.Underwear, PaperdollSlot.Under)]
    [InlineData(BodySlot.LeftEar, PaperdollSlot.Lear)]
    [InlineData(BodySlot.RightEar, PaperdollSlot.Rear)]
    [InlineData(BodySlot.BothEars, PaperdollSlot.Rear)]
    [InlineData(BodySlot.Neck, PaperdollSlot.Neck)]
    [InlineData(BodySlot.LeftFinger, PaperdollSlot.LFinger)]
    [InlineData(BodySlot.RightFinger, PaperdollSlot.RFinger)]
    [InlineData(BodySlot.BothFingers, PaperdollSlot.RFinger)]
    [InlineData(BodySlot.Head, PaperdollSlot.Head)]
    [InlineData(BodySlot.RightHand, PaperdollSlot.RHand)]
    [InlineData(BodySlot.LeftHand, PaperdollSlot.LHand)]
    [InlineData(BodySlot.LrHand, PaperdollSlot.RHand)]
    [InlineData(BodySlot.Gloves, PaperdollSlot.Gloves)]
    [InlineData(BodySlot.Chest, PaperdollSlot.Chest)]
    [InlineData(BodySlot.Legs, PaperdollSlot.Legs)]
    [InlineData(BodySlot.FullArmor, PaperdollSlot.Chest)]
    [InlineData(BodySlot.Feet, PaperdollSlot.Feet)]
    [InlineData(BodySlot.Back, PaperdollSlot.Cloak)]
    [InlineData(BodySlot.AllDress, PaperdollSlot.Chest)]
    [InlineData(BodySlot.Hair, PaperdollSlot.Hair)]
    [InlineData(BodySlot.HairAll, PaperdollSlot.Hair)]
    [InlineData(BodySlot.Hair2, PaperdollSlot.Hair2)]
    public void FromBodySlot_matches_mobius_ct0_interlude(BodySlot body, PaperdollSlot expected) =>
        Assert.Equal(expected, PaperdollIndex.FromBodySlot(body));

    [Fact]
    public void FromBodySlot_returns_null_for_non_wearable_parts()
    {
        Assert.Null(PaperdollIndex.FromBodySlot(BodySlot.None));
        Assert.Equal(PaperdollIndex.TotalSlots, (int)PaperdollSlot.Hair2 + 1);
    }

    [Fact]
    public void Catalog_accessories_use_interlude_hair_body_slots()
    {
        var items = GameData.LoadDefault().Items;
        Assert.Equal(BodySlot.Hair, items.Get(PartyMask).BodySlot);
        Assert.Equal(BodySlot.Hair2, items.Get(CatEars).BodySlot);
        Assert.Equal(BodySlot.Hair, items.Get(LordCrown).BodySlot);
        Assert.Equal(BodySlot.HairAll, items.Get(SantaHat).BodySlot);
    }

    [Fact]
    public void Hair_hair2_and_hairall_equip_to_expected_paperdoll_indexes()
    {
        var inventory = new PlayerInventory(GameData.LoadDefault().Items, firstObjectId: 1);
        var mask = inventory.Add(PartyMask);
        var ears = inventory.Add(CatEars);
        var crown = inventory.Add(LordCrown);
        var hat = inventory.Add(SantaHat);

        inventory.Equip(mask);
        inventory.Equip(ears);
        Assert.Equal(mask, inventory.GetEquipped(PaperdollSlot.Hair));
        Assert.Equal(ears, inventory.GetEquipped(PaperdollSlot.Hair2));
        Assert.Equal(PartyMask, PaperdollItemIds(inventory)[(int)PaperdollSlot.Hair]);
        Assert.Equal(CatEars, PaperdollItemIds(inventory)[(int)PaperdollSlot.Hair2]);
        Assert.Equal(0, PaperdollItemIds(inventory)[(int)PaperdollSlot.Face]);

        inventory.Equip(crown);
        Assert.Equal(crown, inventory.GetEquipped(PaperdollSlot.Hair));
        Assert.Equal(ears, inventory.GetEquipped(PaperdollSlot.Hair2));
        Assert.Null(mask.EquippedSlot);

        inventory.Equip(hat);
        Assert.Equal(hat, inventory.GetEquipped(PaperdollSlot.Hair));
        Assert.Null(inventory.GetEquipped(PaperdollSlot.Hair2));
        Assert.Null(crown.EquippedSlot);

        inventory.Unequip(hat);
        inventory.Equip(ears);
        inventory.Equip(hat);
        Assert.Equal(hat, inventory.GetEquipped(PaperdollSlot.Hair));
        Assert.Null(inventory.GetEquipped(PaperdollSlot.Hair2));
        Assert.Null(ears.EquippedSlot);
    }

    static int[] PaperdollItemIds(PlayerInventory inventory)
    {
        var ids = new int[PaperdollIndex.TotalSlots];
        for (int i = 0; i < ids.Length; i++)
        {
            var item = inventory.GetEquipped((PaperdollSlot)i);
            if (item != null)
                ids[i] = item.ItemId;
        }

        return ids;
    }
}
using Fineage.Game;
using Fineage.Zone;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class InventoryProtocolKindTests
{
    [Fact]
    public void Darins_letter_quest_etc_sends_quest_kind()
    {
        var template = GameData.LoadDefault().Items.Get(687);
        Assert.True(template.QuestItem);
        Assert.Equal(ItemKind.Etc, template.Kind);
        Assert.Equal("quest", InventoryMessages.ProtocolKind(template));
    }

    [Fact]
    public void Quest_weapon_and_armor_keep_equipment_kind()
    {
        var questSword = new ItemTemplate(
            9_000_001, "Quest Sword", ItemKind.Weapon, BodySlot.RightHand, "icon.test",
            WeaponType.Sword, QuestItem: true);
        var questArmor = new ItemTemplate(
            9_000_002, "Quest Armor", ItemKind.Armor, BodySlot.Chest, "icon.test",
            ArmorType: ArmorType.Light, QuestItem: true);
        Assert.Equal("weapon", InventoryMessages.ProtocolKind(questSword));
        Assert.Equal("armor", InventoryMessages.ProtocolKind(questArmor));
    }

    [Fact]
    public void Item_list_entry_maps_quest_etc()
    {
        var items = GameData.LoadDefault().Items;
        var inventory = new PlayerInventory(items, new ItemObjectIdAllocator(1));
        inventory.Add(687, 1);
        var row = InventoryMessages.Entry(inventory.Items[0]);
        Assert.Equal(687, row.ItemId);
        Assert.Equal("quest", row.Kind);
    }
}
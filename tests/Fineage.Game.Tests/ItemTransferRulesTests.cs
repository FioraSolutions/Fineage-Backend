using Fineage.Game;
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class ItemTransferRulesTests
{
    static ItemInstance Item(
        ItemTemplate template,
        int objectId = 1,
        bool augmented = false,
        int shadowMana = -1) =>
        new(objectId, template, 1)
        {
            Option1 = augmented ? 1 : 0,
            ShadowMana = shadowMana
        };

    static ItemTemplate HeroSword() => new(
        6611,
        "Infinity Blade",
        ItemKind.Weapon,
        BodySlot.RightHand,
        "icon.test",
        WeaponType.Sword,
        Equip: new EquipRequirement.HeroIs(true));

    static ItemTemplate QuestEtc() => new(
        999,
        "Quest Token",
        ItemKind.Etc,
        BodySlot.None,
        "icon.test",
        QuestItem: true,
        Tradeable: false,
        Dropable: false,
        Destroyable: false,
        Depositable: false);

    static ItemTemplate ShadowWeapon() => new(
        8821,
        "Shadow Item: Two Handed Sword",
        ItemKind.Weapon,
        BodySlot.LrHand,
        "icon.test",
        WeaponType.Sword,
        Shadow: true);

    [Fact]
    public void Augmented_items_are_never_tradable_or_dropable()
    {
        var template = new ItemTemplate(1864, "Stem", ItemKind.Etc, BodySlot.None, "icon.test", Stackable: true);
        var item = Item(template, augmented: true);
        Assert.False(ItemTransferRules.IsTradable(item));
        Assert.False(ItemTransferRules.IsDropable(item));
    }

    [Fact]
    public void Hero_gear_is_not_tradable_dropable_or_depositable()
    {
        var item = Item(HeroSword());
        Assert.False(ItemTransferRules.IsTradable(item));
        Assert.False(ItemTransferRules.IsDropable(item));
        Assert.False(ItemTransferRules.IsDepositable(item, privateWarehouse: true));
    }

    [Fact]
    public void Quest_items_are_not_destroyable()
    {
        var item = Item(QuestEtc());
        Assert.False(ItemTransferRules.IsDestroyable(item));
        Assert.False(ItemTransferRules.IsTradable(item));
    }

    [Fact]
    public void Clan_deposit_requires_tradable_non_shadow()
    {
        var plain = Item(new ItemTemplate(1060, "Potion", ItemKind.Etc, BodySlot.None, "icon.test", Stackable: true));
        Assert.True(ItemTransferRules.IsDepositable(plain, privateWarehouse: false));

        var shadow = Item(ShadowWeapon());
        Assert.True(ItemTransferRules.IsDepositable(shadow, privateWarehouse: true));
        Assert.False(ItemTransferRules.IsDepositable(shadow, privateWarehouse: false));

        var shadowInstance = Item(
            new ItemTemplate(1, "Timed Shadow", ItemKind.Weapon, BodySlot.RightHand, "icon.test", WeaponType.Sword),
            shadowMana: 100);
        Assert.False(ItemTransferRules.IsDepositable(shadowInstance, privateWarehouse: false));
    }

    [Fact]
    public void Pk_death_filter_blocks_shadow_hero_augmented_and_pet_collar()
    {
        var rules = DeathDropRules.LoadDefault();
        var hero = Item(HeroSword());
        Assert.False(ItemTransferRules.CanDropOnPkDeath(hero, rules.NonDroppableItemIds, petControlItemId: 0));

        var augmented = Item(
            new ItemTemplate(1, "Sword", ItemKind.Weapon, BodySlot.RightHand, "icon.test", WeaponType.Sword),
            augmented: true);
        Assert.False(ItemTransferRules.CanDropOnPkDeath(augmented, rules.NonDroppableItemIds, petControlItemId: 0));

        var shadow = Item(ShadowWeapon());
        Assert.False(ItemTransferRules.CanDropOnPkDeath(shadow, rules.NonDroppableItemIds, petControlItemId: 0));

        var collar = Item(new ItemTemplate(2375, "Wolf", ItemKind.Etc, BodySlot.None, "icon.test"));
        Assert.False(ItemTransferRules.CanDropOnPkDeath(collar, rules.NonDroppableItemIds, petControlItemId: 2375));

        var stem = Item(new ItemTemplate(1864, "Stem", ItemKind.Etc, BodySlot.None, "icon.test", Stackable: true));
        Assert.True(ItemTransferRules.CanDropOnPkDeath(stem, rules.NonDroppableItemIds, petControlItemId: 0));
    }

    [Fact]
    public void Catalog_hero_infinity_blade_has_transfer_flags()
    {
        var items = GameData.LoadDefault().Items;
        var blade = items.Get(6611);
        Assert.False(blade.Tradeable);
        Assert.False(blade.Dropable);
        Assert.False(blade.Depositable);
    }
}
using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class ConditionUsingItemTypeTests
{
    static readonly ItemTemplate HeavyChest = new(26, "Bronze Breastplate", ItemKind.Armor, BodySlot.Chest, "icon", ArmorType: ArmorType.Heavy, PDef: 47);
    static readonly ItemTemplate HeavyLegs = new(34, "Bronze Gaiters", ItemKind.Armor, BodySlot.Legs, "icon", ArmorType: ArmorType.Heavy, PDef: 29);
    static readonly ItemTemplate FullLight = new(23, "Wooden Breastplate", ItemKind.Armor, BodySlot.FullArmor, "icon", ArmorType: ArmorType.Light, PDef: 47);
    static readonly ItemTemplate Sword = new(2, "Long Sword", ItemKind.Weapon, BodySlot.RightHand, "icon", WeaponType.Sword, PAtk: 24);
    static readonly ItemTemplate GreatSword = new(78, "Great Sword", ItemKind.Weapon, BodySlot.LrHand, "icon", WeaponType.Sword, PAtk: 213);
    static readonly ItemTemplate Club = new(4, "Club", ItemKind.Weapon, BodySlot.RightHand, "icon", WeaponType.Blunt, PAtk: 8);
    static readonly ItemTemplate BigBlunt = new(8, "Willow Staff", ItemKind.Weapon, BodySlot.LrHand, "icon", WeaponType.Blunt, PAtk: 11);
    static readonly ItemTemplate Dual = new(2523, "Dual", ItemKind.Weapon, BodySlot.LrHand, "icon", WeaponType.Dual, PAtk: 118);
    static readonly ItemTemplate Fist = new(253, "Spiked Gloves", ItemKind.Weapon, BodySlot.LrHand, "icon", WeaponType.Fist, PAtk: 10);
    static readonly ItemTemplate Shield = new(102, "Round Shield", ItemKind.Armor, BodySlot.LeftHand, "icon", ArmorType: ArmorType.None, ShieldDef: 47, ShieldRate: 20);

    [Fact]
    public void Heavy_needs_chest_and_legs_unless_fullbody()
    {
        Assert.False(ConditionUsingItemType.Matches(Sword, HeavyChest, null, null, ["HEAVY"]));
        Assert.True(ConditionUsingItemType.Matches(Sword, HeavyChest, HeavyLegs, null, ["HEAVY"]));
        Assert.True(ConditionUsingItemType.Matches(null, FullLight, null, null, ["LIGHT"]));
        Assert.False(ConditionUsingItemType.Matches(Sword, HeavyChest, HeavyLegs, null, ["LIGHT", "BOW"]));
    }

    [Fact]
    public void Weapon_and_shield_kinds()
    {
        Assert.True(ConditionUsingItemType.Matches(Sword, null, null, null, ["SWORD"]));
        Assert.False(ConditionUsingItemType.Matches(Sword, null, null, null, ["BOW"]));
        Assert.True(ConditionUsingItemType.Matches(Sword, null, null, Shield, ["SHIELD"]));
        Assert.False(ConditionUsingItemType.Matches(Sword, null, null, null, ["SHIELD"]));
    }

    [Fact]
    public void Acis_one_hand_vs_two_hand_sword_and_blunt()
    {
        Assert.True(ConditionUsingItemType.Matches(Sword, null, null, null, ["SWORD"]));
        Assert.False(ConditionUsingItemType.Matches(Sword, null, null, null, ["BIGSWORD"]));
        Assert.False(ConditionUsingItemType.Matches(GreatSword, null, null, null, ["SWORD"]));
        Assert.True(ConditionUsingItemType.Matches(GreatSword, null, null, null, ["BIGSWORD"]));

        Assert.True(ConditionUsingItemType.Matches(Club, null, null, null, ["BLUNT"]));
        Assert.False(ConditionUsingItemType.Matches(Club, null, null, null, ["BIGBLUNT"]));
        Assert.True(ConditionUsingItemType.Matches(BigBlunt, null, null, null, ["BIGBLUNT"]));
        Assert.False(ConditionUsingItemType.Matches(BigBlunt, null, null, null, ["BLUNT"]));
    }

    [Fact]
    public void Dual_and_dualfist_kinds()
    {
        Assert.True(ConditionUsingItemType.Matches(Dual, null, null, null, ["DUAL"]));
        Assert.True(ConditionUsingItemType.Matches(Fist, null, null, null, ["DUALFIST"]));
        Assert.True(ConditionUsingItemType.Matches(Fist, null, null, null, ["FIST"]));
        Assert.False(ConditionUsingItemType.Matches(Dual, null, null, null, ["DUALFIST"]));
    }
}

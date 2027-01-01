using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// aCis C6 grade penalty compute (pinned L2PcInstance.refreshExpertisePenalty excerpt).
/// Expected values use <see cref="GradePenalty"/> constants matching aCis PcStat, not Fineage fold output.
/// </summary>
public sealed class AcisGradePenaltyTests
{
    [Theory]
    [InlineData(0, 1.0, 0)]
    [InlineData(1, 0.84, 2)]
    [InlineData(2, 0.7056, 4)]
    [InlineData(3, 0.592704, 6)]
    [InlineData(4, 0.49787136, 8)]
    public void Armor_table_matches_acis_pow_and_evasion(int pieces, double speedFactor, int evasionSub)
    {
        Assert.Equal(speedFactor, GradePenalty.ArmorSpeedMultiplier(pieces), 6);
        Assert.Equal(evasionSub, GradePenalty.ArmorEvasionSub(pieces));
    }

    [Fact]
    public void Weapon_boolean_and_armor_piece_count_follow_acis_refresh()
    {
        var inv = new PlayerInventory(new ItemCatalog(
        [
            Weapon(10, CrystalGrade.S),
            Armor(11, CrystalGrade.C, BodySlot.Chest),
            Armor(12, CrystalGrade.C, BodySlot.FullArmor),
            Arrow(13, CrystalGrade.S)
        ]));
        inv.Equip(inv.Add(10));
        inv.Equip(inv.Add(11));
        inv.Equip(inv.Add(12));

        var penalized = GradePenalty.Compute(inv.Items, expertiseIndex: 0, expertiseBonus: 0, enabled: true);
        Assert.Equal(1, penalized.Weapon);
        Assert.Equal(2, penalized.Armor); // full-body replaces chest, counts as 2
        Assert.Equal(1, penalized.SkillLevel);

        var withinRank = GradePenalty.Compute(inv.Items, expertiseIndex: 5, expertiseBonus: 0, enabled: true);
        Assert.Equal(0, withinRank.Weapon);
        Assert.Equal(0, withinRank.Armor);

        inv.Equip(inv.Add(13, 100));
        var noArrow = GradePenalty.Compute(inv.Items, expertiseIndex: 0, expertiseBonus: 0, enabled: true);
        Assert.Equal(1, noArrow.Weapon);
        Assert.Equal(2, noArrow.Armor);

        Assert.Equal(default, GradePenalty.Compute(inv.Items, 0, 0, enabled: false));
    }

    [Fact]
    public void Armor_count_is_capped_at_four_and_bonus_raises_allowed_crystal()
    {
        var inv = new PlayerInventory(new ItemCatalog(
        [
            Armor(1, CrystalGrade.D, BodySlot.Head),
            Armor(2, CrystalGrade.D, BodySlot.Gloves),
            Armor(3, CrystalGrade.D, BodySlot.Feet),
            Armor(4, CrystalGrade.D, BodySlot.Legs),
            Armor(5, CrystalGrade.D, BodySlot.Chest)
        ]));
        foreach (var id in new[] { 1, 2, 3, 4, 5 })
            inv.Equip(inv.Add(id));

        var full = GradePenalty.Compute(inv.Items, 0, 0, enabled: true);
        Assert.Equal(0, full.Weapon);
        Assert.Equal(GradePenalty.MaxArmorPieces, full.Armor);

        var bonus = GradePenalty.Compute(inv.Items, expertiseIndex: 0, expertiseBonus: 1, enabled: true);
        Assert.Equal(0, bonus.Weapon);
        Assert.Equal(0, bonus.Armor);
    }

    static ItemTemplate Weapon(int id, CrystalGrade crystal) =>
        new(id, "w", ItemKind.Weapon, BodySlot.RightHand, "i", WeaponType.Sword, Crystal: crystal);

    static ItemTemplate Armor(int id, CrystalGrade crystal, BodySlot body) =>
        new(id, "a", ItemKind.Armor, body, "i", ArmorType: ArmorType.Heavy, Crystal: crystal);

    static ItemTemplate Arrow(int id, CrystalGrade crystal) =>
        new(id, "arr", ItemKind.Etc, BodySlot.LeftHand, "i", EtcType: EtcItemType.Arrow, Stackable: true, Crystal: crystal);
}
using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Weapon <c>attack_range</c> against Mobius CT0 <c>data/stats/items</c> (counted over every Weapon item there):
/// BOW 500 (item 1307 "Bow", "A temporary item for Kamex", is 5000), POLE 80, FISHINGROD 80, and 40 for SWORD,
/// BLUNT, DAGGER, FIST/DUALFIST, DUAL and ETC. The shadow-item copies (ids 88xx/89xx) were once written without any
/// weapon stats, so a shadow bow shot from melee range (40) and a shadow pole reached 40 with P.Atk 0.
/// </summary>
public class WeaponAttackRangeParityTests
{
    const int KamexTestBowId = 1307;

    static IEnumerable<ItemTemplate> Weapons() =>
        GameData.LoadDefault().Items.Templates.Where(t => t.Kind == ItemKind.Weapon);

    static int MobiusRange(ItemTemplate weapon) => weapon.WeaponType switch
    {
        WeaponType.Bow => weapon.Id == KamexTestBowId ? 5000 : 500,
        WeaponType.Pole => 80,
        WeaponType.FishingRod => 80,
        _ => 40,
    };

    [Fact]
    public void Every_weapon_attack_range_matches_mobius_by_weapon_type()
    {
        var wrong = Weapons()
            .Where(w => w.AttackRange != MobiusRange(w))
            .Select(w => $"{w.Id} {w.Name} {w.WeaponType} range {w.AttackRange}, Mobius {MobiusRange(w)}")
            .ToList();
        Assert.True(wrong.Count == 0, "attack_range differs from Mobius CT0:\n" + string.Join("\n", wrong));
    }

    [Theory]
    [InlineData(WeaponType.Sword, 40)]
    [InlineData(WeaponType.Blunt, 40)]
    [InlineData(WeaponType.Dagger, 40)]
    [InlineData(WeaponType.Pole, 80)]
    [InlineData(WeaponType.Bow, 500)]
    [InlineData(WeaponType.Fist, 40)]
    [InlineData(WeaponType.Dual, 40)]
    public void Ordinary_weapons_of_a_type_share_the_mobius_range(WeaponType type, int range)
    {
        var rows = Weapons().Where(w => w.WeaponType == type && w.Id != KamexTestBowId).ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, w => Assert.Equal(range, w.AttackRange));
    }

    [Fact]
    public void Shadow_weapons_carry_their_own_combat_stats()
    {
        var shadows = Weapons().Where(w => w.Name.StartsWith("Shadow Item:", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(shadows);
        Assert.All(shadows, w =>
        {
            Assert.True(w.PAtk > 0, $"{w.Id} {w.Name} has no P.Atk");
            Assert.True(w.PAtkSpd > 0, $"{w.Id} {w.Name} has no P.Atk.Spd");
        });
    }
}

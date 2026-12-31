using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class CombatStatModsTests
{
    [Fact]
    public void BaseMul_adds_base_times_factor_to_the_folded_stat()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.PAtk, 'b', [0.2], Order: 0x30), 1);
        Assert.Equal(480, mods.Apply(CombatStat.PAtk, 400));
        mods.Add(new SkillStatFunc(CombatStat.PAtk, 'b', [0.1], Order: 0x30), 1);
        Assert.Equal(520, mods.Apply(CombatStat.PAtk, 400));
    }

    [Fact]
    public void BaseMul_scales_with_weapon_base_when_fold_uses_gear_pAtk()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.PAtk, 'b', [0.25], Order: 0x30), 1);
        double daggerBase = 120;
        double swordBase = 240;
        Assert.Equal(daggerBase * 1.25, mods.Apply(CombatStat.PAtk, daggerBase));
        Assert.Equal(swordBase * 1.25, mods.Apply(CombatStat.PAtk, swordBase));
    }

    [Fact]
    public void Apply_is_set_then_mul_then_add()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.PAtk, '=', [100], Order: 0x10), 1);
        mods.Add(new SkillStatFunc(CombatStat.PAtk, 'm', [1.5], Order: 0x30), 1);
        mods.Add(new SkillStatFunc(CombatStat.PAtk, 'a', [10], Order: 0x40), 1);
        Assert.Equal(160, mods.Apply(CombatStat.PAtk, 1)); // (100 * 1.5) + 10
    }

    [Fact]
    public void Catalog_collects_abnormal_sources()
    {
        var cat = SkillStatEffectCatalog.LoadDefault();
        Assert.True(cat.TryGet(1085, out _)); // Acumen
        var mods = cat.Collect([new SkillStatSource(1085, SkillLevel: 3, AbnormalValue: 3)]);
        Assert.NotNull(mods);
        Assert.False(ReferenceEquals(mods, CombatStatMods.None));
        Assert.True(mods!.Apply(CombatStat.MAtkSpd, 100) > 100);
    }

    [Fact]
    public void None_throws_on_add()
    {
        var func = new SkillStatFunc(CombatStat.PAtk, 'a', [1]);
        Assert.Throws<InvalidOperationException>(() => CombatStatMods.None.Add(func, 1));
        Assert.True(CombatStatMods.None.IsEmpty);
    }

    [Fact]
    public void Zero_order_uses_default_for_ordered_stat_on_add()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.PAtk, 'm', [2], Order: 0), 1);
        mods.Add(new SkillStatFunc(CombatStat.PAtk, 'a', [5], Order: 0), 1);
        Assert.Equal(15, mods.Apply(CombatStat.PAtk, 5));
    }

    [Fact]
    public void Spellcraft_halves_mAtkSpd_only_when_not_wearing_magic()
    {
        var cat = SkillStatEffectCatalog.LoadPassives();
        var known = new Dictionary<int, int> { [163] = 1 };
        // Mobius: <not><using kind="MAGIC"/></not> — penalty applies off robes, not on them.
        var robes = cat.CollectPassives(known, wearing: kinds => kinds.Contains("MAGIC")) ?? CombatStatMods.None;
        Assert.Equal(400, robes.Apply(CombatStat.MAtkSpd, 400));
        var other = cat.CollectPassives(known, wearing: _ => false) ?? CombatStatMods.None;
        Assert.Equal(200, other.Apply(CombatStat.MAtkSpd, 400));
    }

    [Fact]
    public void Acis_subDiv_on_darkRes_increases_elemental_defense_multiplier()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.DarkRes, 'v', [30]), 1);
        double defense = mods.AcisElementalDefenseValue(CombatStat.DarkRes);
        Assert.True(defense > 1d, $"subDiv 30 should worsen resist defense factor, got {defense}");
        Assert.Equal(1d / 0.7d, defense, 5);
    }

    [Fact]
    public void Magicians_movement_slows_pAtkSpd_only_when_not_wearing_magic()
    {
        var cat = SkillStatEffectCatalog.LoadPassives();
        var known = new Dictionary<int, int> { [118] = 1 };
        var robes = cat.CollectPassives(known, wearing: kinds => kinds.Contains("MAGIC")) ?? CombatStatMods.None;
        Assert.Equal(300, robes.Apply(CombatStat.PAtkSpd, 300));
        var other = cat.CollectPassives(known, wearing: _ => false) ?? CombatStatMods.None;
        Assert.Equal(240, other.Apply(CombatStat.PAtkSpd, 300));
    }
}

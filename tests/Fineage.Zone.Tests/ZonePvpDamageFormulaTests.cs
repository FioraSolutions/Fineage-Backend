using Fineage.Game;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZonePvpDamageFormulaTests
{
    [Fact]
    public void Physical_auto_uses_pvpPhysDmg_only_in_playable_fights()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.PvpPhysDmg, 'm', [1.1], Order: 0x30), 1);
        mods.Add(new SkillStatFunc(CombatStat.PvpPhysSkillDmg, 'm', [1.2], Order: 0x30), 1);
        double mul = ZoneCombat.PvpAttackerDamageMultiplier(mods, ZoneCombat.PvpDamageChannel.PhysicalAuto, true);
        Assert.Equal(1.1, mul, 3);
        Assert.Equal(1d, ZoneCombat.PvpAttackerDamageMultiplier(mods, ZoneCombat.PvpDamageChannel.PhysicalAuto, false));
    }

    [Fact]
    public void Magic_skill_uses_pvpMagicalDmg()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.PvpMagicalDmg, 'm', [1.05], Order: 0x30), 1);
        double mul = ZoneCombat.PvpAttackerDamageMultiplier(mods, ZoneCombat.PvpDamageChannel.MagicalSkill, true);
        Assert.Equal(1.05, mul, 3);
    }

    [Fact]
    public void Melee_roll_applies_pvp_multiplier_after_random()
    {
        var rnd = new Random(42);
        int without = ZoneCombat.RollMelee(rnd, 500, 100, 100, 50, 0, 0, false, 0, 0, 0, false).Damage;
        rnd = new Random(42);
        int with = ZoneCombat.RollMelee(rnd, 500, 100, 100, 50, 0, 0, false, 0, 0, 0, false,
            hitConditionBonus: 1d, critDamageMod: 1d, weaponTraitBonus: 1d, pvpAttackerMultiplier: 1.1).Damage;
        Assert.Equal((int)(without * 1.1), with);
    }
}
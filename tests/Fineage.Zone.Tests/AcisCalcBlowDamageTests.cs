using Fineage.Game;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Pinned aCis <c>Formulas.calcBlowDamage</c> (power + 70/defence, no P.Atk term).</summary>
public sealed class AcisCalcBlowDamageTests
{
    [Fact]
    public void Mortal_blow_style_power_only_70_over_defence()
    {
        double dmg = ZoneCombat.CalcAcisBlowDamage(
            power: 977,
            ssBoost: 0,
            soulshot: false,
            critDamageMod: 1,
            critDamageAdd: 0,
            targetDefenceMods: CombatStatMods.None,
            defence: 50,
            defenceMultiplier: 1,
            randomMultiplier: 1,
            pvpBonus: 1);
        Assert.Equal(977 * ZoneCombat.AcisBlowDamageCoefficient / 50, dmg, 1);
    }

    [Fact]
    public void Backstab_ss_boost_on_power_and_dagger_wpn_vuln()
    {
        var target = new CombatStatMods();
        target.Add(new SkillStatFunc(CombatStat.DaggerWpnVuln, 'm', [1.2]), level: 1);
        double dmg = ZoneCombat.CalcAcisBlowDamage(
            power: 1107,
            ssBoost: 1.5f,
            soulshot: true,
            critDamageMod: 1,
            critDamageAdd: 0,
            targetDefenceMods: target,
            defence: 100,
            defenceMultiplier: 1,
            randomMultiplier: 1,
            pvpBonus: 1);
        Assert.Equal(1107 * 1.5 * 70 / 100 * 1.2, dmg, 2);
    }

    [Fact]
    public void RollBlowDamage_applies_skill_crit_double_from_baseCritRate()
    {
        var result = ZoneCombat.RollBlowDamage(
            new Seq(0, 0),
            new BlowDamageInput(100, 0, false, 1, 0, CombatStatMods.None, 50, 1, 0, 0, 0),
            baseCritRate: 20,
            strBonus: 1.2);
        Assert.True(result.Critical);
        Assert.Equal((int)(100 * 70 / 50 * 2), result.Damage);
    }

    sealed class Seq(params int[] values) : Random
    {
        int _i;
        public override int Next(int maxValue) => values[_i++ % values.Length] % maxValue;
    }
}
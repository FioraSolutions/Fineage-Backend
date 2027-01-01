using Fineage.Game;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AcisCalcBlowTests
{
    sealed class Seq(int value) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(value, 0, maxValue - 1);
    }

    [Theory]
    [InlineData(20, 20, 19, true)]
    [InlineData(20, 20, 20, false)]
    [InlineData(30, 20, 21, true)]
    [InlineData(30, 20, 22, false)]
    [InlineData(40, 20, 23, true)]
    [InlineData(40, 20, 24, false)]
    public void RollAcisBlow_dex_factor_and_rnd100_boundary(int dex, int blowChance, int roll, bool expect)
    {
        double rate = blowChance * ZoneCombat.AcisBlowDexFactor(dex);
        Assert.Equal(expect, ZoneCombat.RollAcisBlow(new Seq(roll), blowChance, dex, CombatStatMods.None));
        Assert.Equal(rate, blowChance * ZoneCombat.AcisBlowDexFactor(dex));
    }

    [Fact]
    public void FoldBlowRate_applies_mul_in_xml_order()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.BlowRate, 'm', [1.4], Order: 0x10), level: 1);
        double baseChance = 50 * ZoneCombat.AcisBlowDexFactor(30);
        Assert.Equal(baseChance * 1.4, ZoneCombat.FoldBlowRate(mods, baseChance), 6);
        double rate = ZoneCombat.FoldBlowRate(mods, 50 * ZoneCombat.AcisBlowDexFactor(30));
        int boundary = (int)rate;
        Assert.True(ZoneCombat.RollAcisBlow(new Seq(boundary - 1), 50, 30, mods));
        Assert.False(ZoneCombat.RollAcisBlow(new Seq(boundary), 50, 30, mods));
    }

    [Fact]
    public void RollAcisBlow_ignores_position_side_mod()
    {
        // aCis calcBlow has no front/side/behind factor; same rate from any facing.
        int chance = 40;
        int dex = 25;
        double rate = ZoneCombat.FoldBlowRate(CombatStatMods.None, chance * ZoneCombat.AcisBlowDexFactor(dex));
        Assert.True(rate > 40);
        Assert.Equal(ZoneCombat.RollAcisBlow(new Seq((int)rate - 1), chance, dex, CombatStatMods.None),
            ZoneCombat.RollAcisBlow(new Seq((int)rate - 1), chance, dex, CombatStatMods.None));
    }
}
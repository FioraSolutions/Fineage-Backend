using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisCalcManaDamTests
{
    [Fact]
    public void CalcAcisManaDam_matches_pinned_formula()
    {
        // ref/acis-382-stable/Formulas.java:1299-1312 — sqrt(mAtk)*power*(maxMp/97)/mDef
        double damage = ZoneCombat.CalcAcisManaDam(
            mAtk: 10_000,
            mDef: 100,
            targetMaxMp: 970,
            skillPower: 16,
            spiritshotCharge: 0);
        Assert.Equal(160d, damage, precision: 6);
    }

    [Fact]
    public void CalcAcisManaDam_applies_spiritshot_multiplier_to_mAtk()
    {
        double plain = ZoneCombat.CalcAcisManaDam(1_000, 50, 500, 10, spiritshotCharge: 0);
        double ss = ZoneCombat.CalcAcisManaDam(1_000, 50, 500, 10, spiritshotCharge: 1);
        double bss = ZoneCombat.CalcAcisManaDam(1_000, 50, 500, 10, spiritshotCharge: 2);
        Assert.True(ss > plain);
        Assert.True(bss > ss);
        Assert.Equal(ZoneCombat.CalcAcisManaDam(4_000, 50, 500, 10, 0), bss, precision: 6);
    }
}
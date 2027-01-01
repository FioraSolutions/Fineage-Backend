using Fineage.Game;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Golden fold order for <c>blowRate</c> funcs on pinned aCis skills 355 and 409.</summary>
public sealed class AcisBlowRateStatGoldenTests
{
    [Fact]
    public void Focus_Death_355_blowRate_mul_order_0x30()
    {
        var effects = SkillStatEffectCatalog.LoadDefault();
        Assert.True(effects.TryGet(355, out var row));
        var blow = Assert.Single(row.Funcs, f => f.Stat == CombatStat.BlowRate);
        Assert.Equal('m', blow.Op);
        Assert.Equal(0x30, blow.Order);
        Assert.Equal(1.6, blow.ValueAt(1));
        var mods = new CombatStatMods();
        foreach (var f in row.Funcs)
            mods.Add(f, level: 1);
        Assert.Equal(50 * 1.6, ZoneCombat.FoldBlowRate(mods, 50), 6);
    }

    [Fact]
    public void Blow_rate_order_0x10_before_0x30_matches_skill_409_self_buff()
    {
        // Pinned aCis skill 409: self Buff mul blowRate 1.4 @ 0x10 (0400-0499.xml).
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.BlowRate, 'm', [1.4], Order: 0x10), level: 1);
        mods.Add(new SkillStatFunc(CombatStat.BlowRate, 'm', [1.2], Order: 0x30), level: 1);
        Assert.Equal(40 * 1.4 * 1.2, ZoneCombat.FoldBlowRate(mods, 40), 6);
    }
}
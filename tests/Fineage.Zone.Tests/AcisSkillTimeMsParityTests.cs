using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis Interlude 382 <c>Formulas.calcAtkSpd</c> (ref/acis-382-stable/Formulas.java:949-955): skills scale with 333 for magic and physical.
/// Expected values are pinned integers from that Java formula, not <see cref="ZoneCombat.SkillTimeMs"/>.
/// </summary>
public sealed class AcisSkillTimeMsParityTests
{
    /// <summary>aCis <c>calcAtkSpd</c> for a single segment (hit or cool base time).</summary>
    static int AcisCalcAtkSpdMs(int skillTimeMs, int speed) =>
        skillTimeMs <= 0 ? 0 : (int)(skillTimeMs * 333L / Math.Max(1, speed));

    [Theory]
    [InlineData(200, 4000)]
    [InlineData(333, 4000)]
    [InlineData(666, 4000)]
    public void Magic_skill_time_scales_with_m_atk_spd(int mAtkSpd, int baseMs)
    {
        int expected = AcisCalcAtkSpdMs(baseMs, mAtkSpd);
        Assert.Equal(expected, ZoneCombat.SkillTimeMs(baseMs, magic: true, mAtkSpd, pAtkSpd: 1));
    }

    [Theory]
    [InlineData(200, 4000)]
    [InlineData(333, 4000)]
    [InlineData(666, 4000)]
    public void Physical_skill_time_scales_with_p_atk_spd(int pAtkSpd, int baseMs)
    {
        int expected = AcisCalcAtkSpdMs(baseMs, pAtkSpd);
        Assert.Equal(expected, ZoneCombat.SkillTimeMs(baseMs, magic: false, mAtkSpd: 1, pAtkSpd));
    }

    [Fact]
    public void Power_strike_timing_example_patk_476_uses_333_not_300()
    {
        const int hitBase = 1080;
        const int coolBase = 720;
        const int pAtkSpd = 476;
        Assert.Equal(755, AcisCalcAtkSpdMs(hitBase, pAtkSpd));
        Assert.Equal(503, AcisCalcAtkSpdMs(coolBase, pAtkSpd));
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, coolBase, magic: false, mAtkSpd: 333, pAtkSpd,
            spiritshotChargedAtCastStart: false,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.Equal(755, times.HitMs);
        Assert.Equal(503, times.CoolMs);
        Assert.Equal(1258, times.CastMs);
    }

    [Fact]
    public void High_cast_speed_does_not_apply_500ms_floor_when_base_hit_below_500()
    {
        const int hitBase = 499;
        const int fastMAtkSpd = 1000;
        int scaled = AcisCalcAtkSpdMs(hitBase, fastMAtkSpd);
        Assert.Equal(166, scaled);
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, coolBaseMs: 0, magic: true, fastMAtkSpd, pAtkSpd: 333,
            spiritshotChargedAtCastStart: false,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.Equal(scaled, times.HitMs);
        Assert.True(times.HitMs < 500);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(501)]
    public void High_cast_speed_applies_500ms_floor_when_base_hit_at_least_500(int hitBase)
    {
        const int fastMAtkSpd = 1000;
        Assert.True(AcisCalcAtkSpdMs(hitBase, fastMAtkSpd) < 500);
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, coolBaseMs: 0, magic: true, fastMAtkSpd, pAtkSpd: 333,
            spiritshotChargedAtCastStart: false,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.Equal(500, times.HitMs);
    }

    [Fact]
    public void Five_hundred_ms_hit_floor_when_base_hit_at_least_500()
    {
        const int fastMAtkSpd = 1000;
        int raw = AcisCalcAtkSpdMs(500, fastMAtkSpd);
        Assert.Equal(166, raw);
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            500, 0, magic: true, fastMAtkSpd, 333,
            spiritshotChargedAtCastStart: false,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.Equal(500, times.HitMs);
    }

    [Theory]
    [InlineData(1499, 499, 500)]
    [InlineData(1500, 499, 500)]
    [InlineData(1501, 499, 500)]
    public void Hit_time_just_below_at_and_above_500ms_with_floor(int hitBase, int scaledBeforeFloor, int expectedHit)
    {
        const int mAtkSpd = 1000;
        Assert.Equal(scaledBeforeFloor, AcisCalcAtkSpdMs(hitBase, mAtkSpd));
        Assert.True(scaledBeforeFloor < 500);
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, 0, magic: true, mAtkSpd, 333,
            spiritshotChargedAtCastStart: false,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.Equal(expectedHit, times.HitMs);
    }

    [Fact]
    public void Hit_time_just_above_500ms_after_scaling_keeps_raw_value()
    {
        const int hitBase = 1505;
        const int mAtkSpd = 1000;
        Assert.Equal(501, AcisCalcAtkSpdMs(hitBase, mAtkSpd));
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, 0, magic: true, mAtkSpd, 333,
            spiritshotChargedAtCastStart: false,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.Equal(501, times.HitMs);
    }

    [Fact]
    public void Spiritshot_shortens_magic_hit_not_physical()
    {
        const int hitBase = 4000;
        const int coolBase = 500;
        const int mAtkSpd = 500;
        const int pAtkSpd = 476;

        var magicCharged = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, coolBase, magic: true, mAtkSpd, pAtkSpd,
            spiritshotChargedAtCastStart: true,
            staticHitTime: false,
            effectWhileCasting: false);
        var magicPlain = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, coolBase, magic: true, mAtkSpd, pAtkSpd,
            spiritshotChargedAtCastStart: false,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.True(magicCharged.HitMs < magicPlain.HitMs);

        var physCharged = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, coolBase, magic: false, mAtkSpd, pAtkSpd,
            spiritshotChargedAtCastStart: true,
            staticHitTime: false,
            effectWhileCasting: false);
        var physPlain = ZoneCombat.AcisPlayerSkillCastTimes(
            hitBase, coolBase, magic: false, mAtkSpd, pAtkSpd,
            spiritshotChargedAtCastStart: false,
            staticHitTime: false,
            effectWhileCasting: false);
        Assert.Equal(physPlain.HitMs, physCharged.HitMs);
        Assert.Equal(physPlain.CastMs, physCharged.CastMs);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(333)]
    [InlineData(666)]
    public void Static_hit_time_skips_speed_scaling_at_any_attack_speed(int speed)
    {
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            4000, 500, magic: true, speed, speed,
            spiritshotChargedAtCastStart: true,
            staticHitTime: true,
            effectWhileCasting: false);
        Assert.Equal(4000, times.HitMs);
        Assert.Equal(4500, times.CastMs);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(333)]
    [InlineData(666)]
    public void Npc_magic_skill_time_scales_with_m_atk_spd(int mAtkSpd)
    {
        const int hitBase = 1000;
        var times = ZoneCombat.NpcSkillCastTimes(1, hitBase, coolBaseMs: 0, mAtkSpd, pAtkSpd: 278);
        Assert.Equal(AcisCalcAtkSpdMs(hitBase, mAtkSpd), times.HitMs);
    }

    [Fact]
    public void Npc_physical_skill_scales_hit_and_cool_separately_like_begin_cast()
    {
        const int hitBase = 1409;
        const int coolBase = 391;
        const int pAtkSpd = 278;
        int expectedHit = AcisCalcAtkSpdMs(hitBase, pAtkSpd);
        int expectedCool = AcisCalcAtkSpdMs(coolBase, pAtkSpd);
        Assert.Equal(1687, expectedHit);
        Assert.Equal(468, expectedCool);
        var times = ZoneCombat.NpcSkillCastTimes(0, hitBase, coolBase, mAtkSpd: 333, pAtkSpd);
        Assert.Equal(expectedHit, times.HitMs);
        Assert.Equal(expectedHit + expectedCool, times.CastMs);
    }

    [Fact]
    public void Npc_magic_skill_applies_500ms_hit_floor_when_base_hit_at_least_500()
    {
        const int fastMAtkSpd = 1000;
        var times = ZoneCombat.NpcSkillCastTimes(1, 500, 0, fastMAtkSpd, pAtkSpd: 278);
        Assert.Equal(500, times.HitMs);
    }

    [Fact]
    public void Npc_charged_spirit_shortens_magic_cast_timing()
    {
        const int hitBase = 4000;
        const int mAtkSpd = 500;
        var plain = ZoneCombat.NpcSkillCastTimes(1, hitBase, 0, mAtkSpd, pAtkSpd: 278);
        var charged = ZoneCombat.NpcSkillCastTimes(
            1, hitBase, 0, mAtkSpd, pAtkSpd: 278, spiritshotChargedAtCastStart: true);
        Assert.Equal(AcisCalcAtkSpdMs(hitBase, mAtkSpd), plain.HitMs);
        Assert.Equal((int)(plain.HitMs * 0.70), charged.HitMs);
        Assert.True(charged.HitMs < plain.HitMs);
    }
}
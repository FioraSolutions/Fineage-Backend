using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZoneCombatAcisSkillReflectTests
{
    static ZoneCombat.AcisSkillReflectRequest BaseRequest(bool isMagic = true) =>
        new(IgnoreResists: false, CanBeReflected: true, IsMagic: isMagic, AcisCastRange: 600,
            AcisSkillType: "MDAM", ReflectSkillPhysicPct: 0, ReflectSkillMagicPct: 0,
            VengeancePdamPct: 0, VengeanceMdamPct: 0);

    [Fact]
    public void Failed_when_ignoreResists()
    {
        var req = BaseRequest() with { IgnoreResists = true, ReflectSkillMagicPct = 100 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Fact]
    public void Failed_when_canBeReflected_false()
    {
        var req = BaseRequest() with { CanBeReflected = false, ReflectSkillMagicPct = 100 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(41)]
    [InlineData(600)]
    public void Failed_physical_out_of_melee_range(int castRange)
    {
        var req = BaseRequest(isMagic: false) with { AcisCastRange = castRange, AcisSkillType = "PDAM", ReflectSkillPhysicPct = 100 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Fact]
    public void Physical_castRange_at_melee_cap_can_reflect()
    {
        var req = BaseRequest(isMagic: false) with
        {
            AcisCastRange = ZoneCombat.AcisMeleeAttackRange,
            AcisSkillType = "PDAM",
            ReflectSkillPhysicPct = 100,
        };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Succeed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Fact]
    public void Magic_any_range_can_reflect()
    {
        var req = BaseRequest(isMagic: true) with { AcisCastRange = 900, ReflectSkillMagicPct = 100 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Succeed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Theory]
    [InlineData("BUFF")]
    [InlineData("HOT")]
    [InlineData("CONT")]
    public void Excluded_skill_types_never_reflect(string skillType)
    {
        var req = BaseRequest() with { AcisSkillType = skillType, ReflectSkillMagicPct = 100, VengeanceMdamPct = 100 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Fact]
    public void Reflect_uses_magic_stat_when_isMagic()
    {
        var req = BaseRequest(isMagic: true) with { ReflectSkillMagicPct = 50, ReflectSkillPhysicPct = 100 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Succeed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(49), req));
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(50), req));
    }

    [Fact]
    public void Reflect_uses_physical_stat_when_not_magic()
    {
        var req = BaseRequest(isMagic: false) with
        {
            AcisCastRange = 40,
            AcisSkillType = "PDAM",
            ReflectSkillPhysicPct = 30,
            ReflectSkillMagicPct = 100,
        };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Succeed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(29), req));
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(30), req));
    }

    [Fact]
    public void Vengeance_uses_magic_stat_for_magic_damage_types()
    {
        var req = BaseRequest(isMagic: true) with { VengeanceMdamPct = 100, VengeancePdamPct = 0 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Vengeance,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(99), req));
    }

    [Fact]
    public void Vengeance_only_bitmask_without_reflect_succeed_still_non_failed()
    {
        var req = BaseRequest(isMagic: true) with { VengeanceMdamPct = 100, ReflectSkillMagicPct = 0 };
        var reflect = ZoneCombat.CalcSkillReflect(new ScriptedRandom(99), req);
        Assert.Equal(ZoneCombat.AcisSkillReflect.Vengeance, reflect);
        Assert.True(ZoneCombat.SkillReflectBlocksEffect(reflect));
        Assert.False(ZoneCombat.SkillReflectSucceedApplies(reflect, "MDAM", damageSkillPath: true));
    }

    [Fact]
    public void Vengeance_uses_physical_stat_for_physical_damage_types()
    {
        var req = BaseRequest(isMagic: false) with
        {
            AcisCastRange = 40,
            AcisSkillType = "PDAM",
            VengeancePdamPct = 100,
        };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Vengeance,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(99), req));
    }

    [Fact]
    public void Independent_vengeance_then_reflect_can_combine_to_three()
    {
        // vengeance: chance>rnd → 40>39 ✓; reflect: rnd<100 → 0<100 ✓
        var req = BaseRequest(isMagic: true) with
        {
            VengeanceMdamPct = 40,
            ReflectSkillMagicPct = 100,
        };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Succeed | ZoneCombat.AcisSkillReflect.Vengeance,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(39), req));
    }

    [Fact]
    public void Hero_skill_canBeReflected_false_never_reflects()
    {
        var req = BaseRequest() with { CanBeReflected = false, ReflectSkillMagicPct = 100 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Fact]
    public void No_mirror_stats_zero_impact()
    {
        var req = BaseRequest(isMagic: true) with { ReflectSkillMagicPct = 0, VengeanceMdamPct = 0 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Failed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Fact]
    public void Cubic_land_gate_blocks_on_any_non_failed_reflect()
    {
        var req = BaseRequest() with { ReflectSkillMagicPct = 5 };
        var reflect = ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req);
        Assert.NotEqual(ZoneCombat.AcisSkillReflect.Failed, reflect);
        Assert.True(ZoneCombat.SkillReflectBlocksEffect(reflect));
    }

    [Fact]
    public void Cubic_block_predicate_matches_failed_only()
    {
        Assert.False(ZoneCombat.SkillReflectBlocksEffect(ZoneCombat.AcisSkillReflect.Failed));
        Assert.True(ZoneCombat.SkillReflectBlocksEffect(ZoneCombat.AcisSkillReflect.Succeed));
        Assert.True(ZoneCombat.SkillReflectBlocksEffect(ZoneCombat.AcisSkillReflect.Vengeance));
        Assert.True(ZoneCombat.SkillReflectBlocksEffect(
            ZoneCombat.AcisSkillReflect.Succeed | ZoneCombat.AcisSkillReflect.Vengeance));
    }

    [Theory]
    [InlineData("DEBUFF", true)]
    [InlineData("FEAR", true)]
    [InlineData("SPOIL", false)]
    [InlineData("CANCEL", false)]
    [InlineData("", false)]
    public void AcisContinuousReflectSwap_matches_acis_continuous_types(string skillType, bool swaps) =>
        Assert.Equal(swaps, ZoneCombat.AcisContinuousReflectSwap(skillType));

    [Fact]
    public void Debuff_skill_type_still_rolls_reflect_not_excluded()
    {
        var req = BaseRequest() with { AcisSkillType = "DEBUFF", ReflectSkillMagicPct = 100 };
        Assert.Equal(ZoneCombat.AcisSkillReflect.Succeed,
            ZoneCombat.CalcSkillReflect(new ScriptedRandom(0), req));
    }

    [Theory]
    [InlineData("MDAM", (byte)3, true, true)]
    [InlineData("MDAM", (byte)1, true, true)]
    [InlineData("BLOW", (byte)3, true, false)]
    [InlineData("BLOW", (byte)1, true, true)]
    [InlineData("DEBUFF", (byte)3, false, false)]
    [InlineData("DEBUFF", (byte)1, false, true)]
    public void SkillReflectSucceedApplies_matches_acis_handler_semantics(
        string skillType, byte reflect, bool damagePath, bool expected) =>
        Assert.Equal(expected,
            ZoneCombat.SkillReflectSucceedApplies((ZoneCombat.AcisSkillReflect)reflect, skillType, damagePath));

    [Fact]
    public void Vengeance_counter_formula_matches_acis_pdam()
    {
        int damage = ZoneCombat.AcisVengeanceCounterDamage(1000, 500);
        Assert.Equal(1400, damage);
    }

    sealed class ScriptedRandom(int next) : Random
    {
        int _next = next;

        public override int Next(int maxValue)
        {
            if (maxValue == 100)
                return _next;
            return base.Next(maxValue);
        }
    }
}
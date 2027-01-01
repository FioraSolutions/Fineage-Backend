using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>CharEffectList.addEffectFromQueue</c> stack groups (<c>stackType</c> / <c>stackOrder</c>) and
/// <see cref="EffectListSlotPolicy"/> buff caps.
/// </summary>
public sealed class ZoneAbnormalStackTests
{
    const string FocusDagger = "focus_dagger";
    static readonly EffectListSlotPolicy.SkillResolver BuffOnly = new(_ => false, _ => false, _ => "BUFF");

    static List<ZoneAbnormalEntry> List() => new();

    static ZoneAbnormalApplyArgs Args(
        int id,
        float stackOrder,
        string stackType,
        int level = 1,
        int abnormalLevel = 0,
        int maxBuff = int.MaxValue,
        string acisType = "BUFF",
        bool debuff = false) => new()
        {
            EffectId = id,
            AbnormalLevel = abnormalLevel > 0 ? abnormalLevel : level,
            DurationSeconds = 120,
            NowUnixMs = 0,
            SkillLevel = level,
            StackType = stackType,
            StackOrder = stackOrder,
            MaxBuffCount = maxBuff,
            SkillResolver = BuffOnly,
            AcisSkillType = acisType,
            IsDebuff = debuff
        };

    [Fact]
    public void Same_stack_equal_order_replaces_and_refreshes_duration()
    {
        var list = List();
        Assert.True(ZoneAbnormals.Apply(list, Args(356, 1, FocusDagger)));
        Assert.True(ZoneAbnormals.Apply(list, Args(357, 1, FocusDagger)));
        Assert.Single(list);
        Assert.Equal(357, list[0].Id);
        Assert.True(list[0].StackInUse);
    }

    [Fact]
    public void Same_stack_higher_order_replaces_active()
    {
        var list = List();
        Assert.True(ZoneAbnormals.Apply(list, Args(1003, 1, "pa_up", level: 1)));
        Assert.True(ZoneAbnormals.Apply(list, Args(1068, 3, "pa_up", level: 3)));
        Assert.Equal(2, list.Count);
        Assert.Equal(3, Assert.Single(list, e => e.StackInUse).StackOrder);
    }

    [Fact]
    public void Same_stack_lower_order_is_suspended_not_rejected()
    {
        var list = List();
        Assert.True(ZoneAbnormals.Apply(list, Args(1068, 3, "pa_up", level: 3)));
        Assert.True(ZoneAbnormals.Apply(list, Args(1068, 2, "pa_up", level: 2)));
        Assert.Equal(2, list.Count);
        var active = Assert.Single(list, e => e.StackInUse);
        Assert.Equal(3, active.StackOrder);
        var suspended = Assert.Single(list, e => !e.StackInUse);
        Assert.Equal(2, suspended.StackOrder);
    }

    [Fact]
    public void Expiring_higher_stack_restores_lower()
    {
        var list = List();
        ZoneAbnormals.Apply(list, Args(1068, 3, "pa_up", level: 3));
        ZoneAbnormals.Apply(list, Args(1003, 2, "pa_up", level: 2));
        list.First(e => e.StackOrder == 3).ExpiresAtUnixMs = 1;
        Assert.True(ZoneAbnormals.TickExpired(list, 2));
        Assert.Single(list);
        Assert.True(list[0].StackInUse);
        Assert.Equal(2, list[0].StackOrder);
    }

    [Fact]
    public void Different_stack_types_stack()
    {
        var list = List();
        Assert.True(ZoneAbnormals.Apply(list, Args(1068, 3, "pa_up", level: 3)));
        Assert.True(ZoneAbnormals.Apply(list, Args(1040, 3, "pd_up", level: 3)));
        Assert.Equal(2, list.Count);
        Assert.All(list, e => Assert.True(e.StackInUse));
    }

    [Fact]
    public void None_stack_replaces_same_skill_only()
    {
        var list = List();
        Assert.True(ZoneAbnormals.Apply(list, Args(286, 1, "none", abnormalLevel: 1)));
        Assert.True(ZoneAbnormals.Apply(list, Args(1381, 1, "none")));
        Assert.True(ZoneAbnormals.Apply(list, Args(286, 1, "none", abnormalLevel: 2)));
        Assert.Equal(2, list.Count);
        var provoke = Assert.Single(list, e => e.Id == 286);
        Assert.Equal(2, provoke.Value);
    }

    [Fact]
    public void Buff_cap_evicts_oldest_buff_when_full()
    {
        var list = List();
        for (int i = 0; i < 20; i++)
            Assert.True(ZoneAbnormals.Apply(list, Args(10_000 + i, 1, $"slot_{i}", maxBuff: 20)));
        Assert.Equal(20, EffectListSlotPolicy.CountBuffSlots(list, BuffOnly));
        Assert.True(ZoneAbnormals.Apply(list, Args(20_001, 1, "incoming", maxBuff: 20)));
        Assert.Equal(20, list.Count);
        Assert.DoesNotContain(list, e => e.Id == 10_000);
        Assert.Contains(list, e => e.Id == 20_001);
    }

    [Fact]
    public void Divine_inspiration_lv4_allows_24_buff_slots()
    {
        Assert.Equal(24, EffectListSlotPolicy.MaxBuffCount(4));
        var list = List();
        for (int i = 0; i < 24; i++)
            Assert.True(ZoneAbnormals.Apply(list, Args(30_000 + i, 1, $"d_{i}", maxBuff: 24)));
        Assert.Equal(24, EffectListSlotPolicy.CountBuffSlots(list, BuffOnly));
        Assert.True(ZoneAbnormals.Apply(list, Args(30_999, 1, "extra", maxBuff: 24)));
        Assert.Equal(24, list.Count);
    }

    [Fact]
    public void Dances_do_not_count_toward_buff_cap()
    {
        var list = List();
        list.Add(new ZoneAbnormalEntry { Id = 271, ExpiresAtUnixMs = 120_000, StackType = "dance_test", StackOrder = 1 });
        Assert.True(SkillPersistRules.IsDance(271));
        Assert.Equal(0, EffectListSlotPolicy.CountBuffSlots(list, BuffOnly));
        Assert.Equal(1, EffectListSlotPolicy.CountActiveDances(list));
    }

    [Fact]
    public void Stacking_buff_does_not_trigger_eviction()
    {
        var list = List();
        for (int i = 0; i < 20; i++)
            Assert.True(ZoneAbnormals.Apply(list, Args(40_000 + i, 1, $"cap_{i}", maxBuff: 20)));
        int before = list.Count;
        Assert.True(ZoneAbnormals.Apply(list, Args(40_000, 1, "cap_0", maxBuff: 20)));
        Assert.Equal(before, list.Count);
    }

    [Fact]
    public void Duplicate_debuff_signature_is_rejected()
    {
        var list = List();
        var debuffResolver = new EffectListSlotPolicy.SkillResolver(_ => true, _ => false, _ => "DEBUFF");
        var a = Args(123, 1, "stun", debuff: true) with { SkillResolver = debuffResolver, AcisSkillType = "DEBUFF" };
        Assert.True(ZoneAbnormals.Apply(list, a));
        Assert.False(ZoneAbnormals.Apply(list, a));
        Assert.Single(list);
    }
}
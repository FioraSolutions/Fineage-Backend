using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class SkillStatEffectOrderedStatTests
{
    [Fact]
    public void FoldOrderedStat_focus_attack_set_overrides_mastery_and_fell_swoop_adds()
    {
        var passives = SkillStatEffectCatalog.LoadPassives();
        var actives = SkillStatEffectCatalog.LoadDefault();
        var known = new Dictionary<int, int> { [216] = 45, [3599] = 1 };
        var abnormal = new[] { new SkillStatSource(421, SkillLevel: 5, AbnormalValue: 5) };
        int withBuffs = (int)SkillStatEffectCatalog.FoldOrderedStat(
            CombatStat.AtkCountMax, passives, actives, known, abnormal, _ => true, init: 0);
        Assert.Equal(19, withBuffs); // 0 + 10 (216 lv45) + 4 (3599) + 5 (421)

        var focus = new[] { new SkillStatSource(317, SkillLevel: 1, AbnormalValue: 1) };
        int focused = (int)SkillStatEffectCatalog.FoldOrderedStat(
            CombatStat.AtkCountMax,
            passives,
            actives,
            known,
            abnormal.Concat(focus),
            _ => true,
            init: 0);
        Assert.Equal(1, focused);
    }

    [Fact]
    public void Polearm_mastery_then_focus_attack_same_as_reverse_learn_order()
    {
        var passives = SkillStatEffectCatalog.LoadPassives();
        var actives = SkillStatEffectCatalog.LoadDefault();
        var abnormal = new[] { new SkillStatSource(421, SkillLevel: 5, AbnormalValue: 5) };
        var focus = new[] { new SkillStatSource(317, SkillLevel: 1, AbnormalValue: 1) };

        var knownA = new Dictionary<int, int> { [216] = 45, [3599] = 1 };
        var knownB = new Dictionary<int, int> { [3599] = 1, [216] = 45 };
        int a = (int)SkillStatEffectCatalog.FoldOrderedStat(
            CombatStat.AtkCountMax, passives, actives, knownA, abnormal.Concat(focus), _ => true, init: 0);
        int b = (int)SkillStatEffectCatalog.FoldOrderedStat(
            CombatStat.AtkCountMax, passives, actives, knownB, abnormal.Concat(focus), _ => true, init: 0);
        Assert.Equal(a, b);
        Assert.Equal(1, a);
    }

    [Fact]
    public void Passive_basemul_then_buff_mul_on_crit_rate_follows_global_order()
    {
        var passives = SkillStatEffectCatalog.LoadPassives();
        var actives = SkillStatEffectCatalog.LoadDefault();
        var known = new Dictionary<int, int> { [137] = 3 };
        var buff = new[] { new SkillStatSource(269, SkillLevel: 1, AbnormalValue: 1) };
        double folded = SkillStatEffectCatalog.FoldOrderedStat(
            CombatStat.CritRate, passives, actives, known, buff, _ => true, init: 100);
        Assert.Equal(280, folded, 0);
    }

    [Fact]
    public void Polearm_mastery_216_row_includes_atk_count_max()
    {
        var passives = SkillStatEffectCatalog.LoadPassives();
        Assert.True(passives.TryGet(216, out var row));
        Assert.Contains(row.Funcs, f => f.Stat == CombatStat.AtkCountMax && f.Using is ["POLE"]);
    }
}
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
        int withBuffs = SkillStatEffectCatalog.FoldOrderedStat(
            CombatStat.AtkCountMax, passives, actives, known, abnormal, _ => true, init: 0);
        Assert.Equal(19, withBuffs); // 0 + 10 (216 lv45) + 4 (3599) + 5 (421)

        var focus = new[] { new SkillStatSource(317, SkillLevel: 1, AbnormalValue: 1) };
        int focused = SkillStatEffectCatalog.FoldOrderedStat(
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
    public void Polearm_mastery_216_row_includes_atk_count_max()
    {
        var passives = SkillStatEffectCatalog.LoadPassives();
        Assert.True(passives.TryGet(216, out var row));
        Assert.Contains(row.Funcs, f => f.Stat == CombatStat.AtkCountMax && f.Using is ["POLE"]);
    }
}
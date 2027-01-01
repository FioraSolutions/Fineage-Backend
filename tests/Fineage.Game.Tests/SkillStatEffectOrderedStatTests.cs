using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class SkillStatEffectOrderedStatTests
{
    static CombatStatMods FoldPlayerLike(
        IReadOnlyDictionary<int, int> passives,
        IEnumerable<SkillStatSource> abnormals)
    {
        var passiveCat = SkillStatEffectCatalog.LoadPassives();
        var activeCat = SkillStatEffectCatalog.LoadDefault();
        var mods = passiveCat.CollectPassives(passives, _ => true);
        return activeCat.Collect(abnormals, wearing: _ => true, mods: mods) ?? mods ?? CombatStatMods.None;
    }

    [Fact]
    public void Focus_attack_set_overrides_mastery_and_fell_swoop_adds_on_atk_count_max()
    {
        var passives = new Dictionary<int, int> { [216] = 45, [3599] = 1 };
        var fell = new[] { new SkillStatSource(421, SkillLevel: 1, AbnormalValue: 1) };
        var focus = new[] { new SkillStatSource(317, SkillLevel: 1, AbnormalValue: 1) };
        int withBuffs = (int)FoldPlayerLike(passives, fell).Apply(CombatStat.AtkCountMax, 0);
        Assert.Equal(15, withBuffs);
        int focused = (int)FoldPlayerLike(passives, fell.Concat(focus)).Apply(CombatStat.AtkCountMax, 0);
        Assert.Equal(1, focused);
    }

    [Fact]
    public void Polearm_mastery_then_focus_attack_same_as_reverse_learn_order()
    {
        var passivesA = new Dictionary<int, int> { [216] = 45 };
        var passivesB = new Dictionary<int, int> { [3599] = 1, [216] = 45 };
        var fell = new[] { new SkillStatSource(421, SkillLevel: 1, AbnormalValue: 1) };
        var focus = new[] { new SkillStatSource(317, SkillLevel: 1, AbnormalValue: 1) };
        int a = (int)FoldPlayerLike(passivesA, fell.Concat(focus)).Apply(CombatStat.AtkCountMax, 0);
        int b = (int)FoldPlayerLike(passivesB, fell.Concat(focus)).Apply(CombatStat.AtkCountMax, 0);
        Assert.Equal(a, b);
        Assert.Equal(1, a);
    }

    [Fact]
    public void Passive_basemul_then_buff_mul_on_crit_rate_follows_global_order()
    {
        var passives = new Dictionary<int, int> { [137] = 3 };
        var buff = new[] { new SkillStatSource(269, SkillLevel: 1, AbnormalValue: 1) };
        double folded = FoldPlayerLike(passives, buff).Apply(CombatStat.CritRate, 100);
        // aCis Song of Hunter 269: basemul +1.0 rCrit with Expand Critical 137 basemul +0.2 at lv3.
        Assert.Equal(240, folded, 0);
    }

    [Fact]
    public void Polearm_mastery_216_row_includes_atk_count_max()
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(216, out var row));
        Assert.Contains(row.Funcs, f => f.Stat == CombatStat.AtkCountMax && f.Op == 'a');
    }

    [Fact]
    public void Crit_rate_behind_position_ignored_when_collecting_from_front()
    {
        var mini = SkillStatEffectCatalog.Parse(
            """{"skills":[{"skillId":99001,"levels":1,"effects":[{"stat":"critRate","op":"mul","values":[1.5],"position":"behind","order":48}]}]}""",
            source: "inline",
            strictPassives: false);
        var sources = new[] { new SkillStatSource(99_001, 1, 1) };
        Assert.Equal(100d, mini.Collect(sources, position: SkillPosition.Front)!.Apply(CombatStat.CritRate, 100));
        Assert.Equal(150d, mini.Collect(sources, position: SkillPosition.Behind)!.Apply(CombatStat.CritRate, 100));
    }
}
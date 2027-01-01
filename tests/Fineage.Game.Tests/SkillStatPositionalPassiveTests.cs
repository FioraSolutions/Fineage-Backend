using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class SkillStatPositionalPassiveTests
{
    [Fact]
    public void CollectPositionalPassives_applies_back_blow_only_from_behind()
    {
        const int BackBlow = 3018;
        var cat = SkillStatEffectCatalog.LoadPassives();
        var known = new Dictionary<int, int> { [BackBlow] = 1 };

        double front = (cat.CollectPositionalPassives(known, SkillPosition.Front, _ => true) ?? CombatStatMods.None)
            .Apply(CombatStat.CritRatePos, 100);
        double behind = (cat.CollectPositionalPassives(known, SkillPosition.Behind, _ => true) ?? CombatStatMods.None)
            .Apply(CombatStat.CritRatePos, 100);

        Assert.Equal(100, front);
        Assert.Equal(171, behind, 3);
    }
}
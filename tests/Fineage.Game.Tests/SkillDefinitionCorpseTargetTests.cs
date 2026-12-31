using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class SkillDefinitionCorpseTargetTests
{
    [Theory]
    [InlineData("CORPSE_MOB", true, false, false)]
    [InlineData("AREA_CORPSE_MOB", true, true, false)]
    [InlineData("CORPSE_ALLY", false, false, true)]
    [InlineData("AURA_CORPSE_MOB", false, false, true)]
    [InlineData("ONE", false, false, false)]
    public void Corpse_target_classification_matches_acis_target_types(
        string targetType, bool singleApproach, bool areaCorpseMob, bool casterCentered)
    {
        Assert.Equal(singleApproach, SkillDefinition.IsSingleCorpseApproachTarget(targetType));
        Assert.Equal(areaCorpseMob, SkillDefinition.IsAreaCorpseMobTarget(targetType));
        Assert.Equal(casterCentered, SkillDefinition.IsCasterCenteredCorpseTarget(targetType));
    }
}
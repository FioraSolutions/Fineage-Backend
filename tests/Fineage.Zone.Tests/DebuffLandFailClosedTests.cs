using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Catalog guard: rolling debuffs without land-rate rows fail load validation (runtime refuses to land).</summary>
public sealed class DebuffLandFailClosedTests
{
    [Fact]
    public void Rolling_debuff_missing_basicProperty_fails_validation()
    {
        var levels = new[] { new SkillLevelData(1, 10, 0, magicLevel: 50) };
        var bad = new SkillDefinition(9_9002, "Test", false, "A2", "TARGET", 600, 1000, 30, true, levels)
        {
            ActivateRate = 80,
            BasicProperty = "",
        };
        Assert.NotNull(DebuffLandMetadata.ValidateLandRateFields(bad));
    }
}
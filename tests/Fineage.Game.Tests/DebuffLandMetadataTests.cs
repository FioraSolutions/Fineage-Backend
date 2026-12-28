using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class DebuffLandMetadataTests
{
    [Fact]
    public void Every_debuff_in_skills_json_has_land_rate_metadata_or_guaranteed_activate_rate()
    {
        var catalog = GameData.LoadDefault().Skills;
        var errors = DebuffLandMetadata.CollectValidationErrors(catalog);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void Skill_4038_has_rolling_land_metadata_from_mobius()
    {
        var skill = GameData.LoadDefault().Skills.Require(4038);
        Assert.True(skill.IsDebuff);
        Assert.Equal(80, skill.ActivateRate);
        Assert.Equal("WIT", skill.BasicProperty);
        Assert.Equal(10, skill.LevelData(1).MagicLevel);
    }
}
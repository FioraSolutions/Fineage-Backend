using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisSkillReflectMetadataTests
{
    [Fact]
    public void LoadDefault_skills_have_acis_skill_type()
    {
        var game = GameData.LoadDefault();
        var heroic = game.Skills.Find(1375);
        Assert.NotNull(heroic);
        Assert.Equal("MUTE", heroic!.AcisSkillType);
        Assert.False(heroic.CanBeReflected);
        Assert.Equal(-1, heroic.AcisCastRange);
    }
}
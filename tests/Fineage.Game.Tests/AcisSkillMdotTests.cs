using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisSkillMdotTests
{
    [Theory]
    [InlineData(1338, 10, 3, 72)]
    [InlineData(1339, 5, 2, 40)]
    [InlineData(1343, 5, 2, 40)]
    public void Vortex_suite_mdot_rows_match_acis_xml(int skillId, int ticks, int periodSeconds, double mpPerTick)
    {
        var mdots = SkillMdotCatalog.LoadDefault();
        Assert.True(mdots.TryGet(skillId, out var row));
        Assert.Equal(periodSeconds, row.PeriodSeconds);
        Assert.Equal(ticks, row.TickCountAt(1));
        Assert.Equal(mpPerTick, row.MpAt(1));
    }

    [Fact]
    public void Registered_mdot_rows_validate_against_skills_json()
    {
        var catalog = SkillCatalog.Load(Path.Combine(AppContext.BaseDirectory, "data", SkillCatalog.FileName));
        var mdots = SkillMdotCatalog.LoadDefault();
        var errors = AcisSkillMdotMetadata.CollectValidationErrors(catalog.Skills, mdots);
        Assert.Empty(errors);
    }
}
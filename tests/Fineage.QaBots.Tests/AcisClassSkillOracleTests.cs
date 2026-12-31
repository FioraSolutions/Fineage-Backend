using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class AcisClassSkillOracleTests
{
    [Theory]
    [InlineData(0, 10)]
    [InlineData(18, 10)]
    [InlineData(25, 10)]
    public void PickQaActiveSkill_loads_from_acis_xml(int classId, int level)
    {
        var oracle = new AcisClassSkillOracle(AcisClassSkillOracle.FindRepoRoot());
        var skill = oracle.PickQaActiveSkill(classId, level);
        Assert.True(skill.IsActive);
        Assert.True(skill.MpConsume > 0);
        Assert.True(skill.ReuseDelayMs > 0);
    }

    [Theory]
    [InlineData(0, 10, true)]
    [InlineData(18, 10, true)]
    [InlineData(44, 10, false)]
    public void TryWeaponRefusalSkill_follows_acis_class_grants(int classId, int level, bool expected)
    {
        var oracle = new AcisClassSkillOracle(AcisClassSkillOracle.FindRepoRoot());
        Assert.Equal(expected, oracle.TryWeaponRefusalSkill(classId, level, out var skill));
        if (expected)
            Assert.Equal(56, skill.SkillId);
    }

    [Fact]
    public void Power_strike_level1_matches_acis_mp_and_reuse()
    {
        var skills = new AcisSkillXmlIndex(AcisClassSkillOracle.FindRepoRoot());
        var ps = skills.Load(3, 1);
        Assert.Equal(10, ps.MpConsume);
        Assert.Equal(13000, ps.ReuseDelayMs);
        Assert.Contains("SWORD", ps.WeaponsAllowed, StringComparison.OrdinalIgnoreCase);
    }
}
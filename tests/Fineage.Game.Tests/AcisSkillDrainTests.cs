using Fineage.Game.Skills;
using Xunit;

using static Fineage.Game.Tests.DebuffLandGuaranteedRegistryTests;

namespace Fineage.Game.Tests;

public sealed class AcisSkillDrainTests
{
    [Theory]
    [InlineData(100, true, 80, 500, 20)]
    [InlineData(50, true, 80, 500, 0)]
    [InlineData(120, true, 80, 500, 40)]
    [InlineData(500, false, 0, 120, 120)]
    [InlineData(80, false, 0, 200, 80)]
    [InlineData(100, false, 80, 500, 100)]
    public void DrainBase_matches_L2SkillDrain(int damage, bool targetPlayable, int cp, int hp, int expected) =>
        Assert.Equal(expected, AcisSkillDrain.DrainBase(damage, targetPlayable, cp, hp));

    [Fact]
    public void HpAdd_combines_absorbAbs_and_absorbPart()
    {
        Assert.Equal(105, AcisSkillDrain.HpAdd(0, 0, 105));
        Assert.Equal(20, AcisSkillDrain.HpAdd(100, 0.2, 0));
        Assert.Equal(61, AcisSkillDrain.HpAdd(100, 0.4, 21));
    }

    [Fact]
    public void Catalog_DRAIN_skills_match_acis_drain_absorb_golden()
    {
        var root = FindRepoRoot();
        var goldenPath = Path.Combine(root, "tests/Fineage.Game.Tests/Fixtures/acis-drain-absorb-golden.json");
        var golden = System.Text.Json.JsonSerializer.Deserialize<DrainGoldenFile>(
            File.ReadAllText(goldenPath),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(golden);
        var catalog = SkillCatalog.Load(Path.Combine(root, "data/skills.json"));
        foreach (var expect in golden.DrainSkills)
        {
            var skill = catalog.Require(expect.SkillId);
            Assert.True(skill.IsAcisDrain);
            Assert.Equal(expect.Levels.Count, skill.MaxLevel);
            for (int i = 0; i < expect.Levels.Count; i++)
            {
                int level = expect.Levels[i].Level;
                Assert.True(skill.TryLevelData(level, out var row));
                Assert.Equal(expect.Levels[i].AbsorbPart, row.AbsorbPart);
                Assert.Equal(expect.Levels[i].AbsorbAbs, row.AbsorbAbs);
            }
        }
    }

    sealed class DrainGoldenFile
    {
        public List<DrainGoldenSkill> DrainSkills { get; set; } = [];
    }

    sealed class DrainGoldenSkill
    {
        public int SkillId { get; set; }
        public List<DrainGoldenLevel> Levels { get; set; } = [];
    }

    sealed class DrainGoldenLevel
    {
        public int Level { get; set; }
        public double AbsorbPart { get; set; }
        public int AbsorbAbs { get; set; }
    }
}
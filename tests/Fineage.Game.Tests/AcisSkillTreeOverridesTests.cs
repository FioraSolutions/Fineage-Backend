using Fineage.Game;
using Fineage.Game.Recipes;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisSkillTreeOverridesTests
{
    static readonly int[] BaseClassesWithCreateCommonL1 = [0, 10, 18, 25, 31, 38, 44, 49, 53];

    [Fact]
    public void Overrides_file_grants_create_common_item_level_one_on_every_acis_base_class()
    {
        var catalog = GameData.LoadDefault().SkillTrees;
        foreach (int classId in BaseClassesWithCreateCommonL1)
        {
            var tree = catalog.FindClass(classId);
            Assert.NotNull(tree);
            var row = Assert.Single(tree!.Skills, s => s.SkillId == RecipeCatalog.CreateCommonSkillId && s.Level == 1);
            Assert.Equal(1, row.GetLevel);
            Assert.True(row.AutoGet);
            Assert.False(row.LearnedByNpc);
        }
    }

    [Fact]
    public void Loaded_skill_trees_apply_acis_skill_tree_overrides_json()
    {
        string dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)!;
        var baseOnly = SkillTreeCatalog.Parse(
            File.ReadAllText(Path.Combine(dataDir, SkillTreeCatalog.FileName)),
            SkillTreeCatalog.FileName);
        var withOverrides = SkillTreeCatalog.Load(Path.Combine(dataDir, SkillTreeCatalog.FileName));
        var overrides = AcisSkillTreeOverridesCatalog.Load(Path.Combine(dataDir, AcisSkillTreeOverridesCatalog.FileName));

        foreach (var row in overrides.Rows)
        {
            var entry = row.Entry;
            var expected = withOverrides.FindClass(row.ClassId)!.Skills
                .First(s => s.SkillId == entry.SkillId && s.Level == entry.Level);
            Assert.Equal(entry.GetLevel, expected.GetLevel);
            Assert.Equal(entry.AutoGet, expected.AutoGet);
            Assert.Equal(entry.LearnedByNpc, expected.LearnedByNpc);
            Assert.Equal(entry.LevelUpSp, expected.LevelUpSp);
        }

        Assert.NotSame(baseOnly.Trees, withOverrides.Trees);
    }
}
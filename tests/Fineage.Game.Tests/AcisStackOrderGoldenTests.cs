using System.Text.Json;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>Generated <c>data/acis-skill-effect-stack.json</c> matches pinned aCis sample rows.</summary>
public sealed class AcisStackOrderGoldenTests
{
    static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    static string JsonPath => Path.Combine(RepoRoot, "data", "acis-skill-effect-stack.json");

    [Fact]
    public void Catalog_loads_and_matches_xml_sample_rows()
    {
        var catalog = AcisSkillEffectStackCatalog.Parse(File.ReadAllText(JsonPath));
        using var doc = JsonDocument.Parse(File.ReadAllText(JsonPath));
        int skillCount = doc.RootElement.GetProperty("skills").EnumerateObject().Count();
        Assert.InRange(skillCount, 900, 1200);

        AssertStack(catalog, 1068, 1, "pa_up", 1f, "BUFF", false);
        AssertStack(catalog, 1068, 3, "pa_up", 3f, "BUFF", false);
        AssertStack(catalog, 1040, 3, "pd_up", 3f, "BUFF", false);
        AssertStack(catalog, 356, 1, "focus_dagger", 1f, "BUFF", false);
        AssertStack(catalog, 1002, 2, "casting_time_down", 2f, "BUFF", false);
    }

    static void AssertStack(
        AcisSkillEffectStackCatalog catalog,
        int skillId,
        int level,
        string stackType,
        float stackOrder,
        string skillType,
        bool debuff)
    {
        Assert.True(catalog.TryGet(skillId, level, out var row), $"skill {skillId} lv{level}");
        Assert.Equal(stackType, row.StackType);
        Assert.Equal(stackOrder, row.StackOrder);
        Assert.Equal(skillType, row.AcisSkillType);
        Assert.Equal(debuff, row.IsDebuff);
    }
}
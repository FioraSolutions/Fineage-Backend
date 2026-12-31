using System.Text.Json;
using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisCastConditionPrBTests
{
    static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void Handwritten_pr_b_goldens_match_skills_json()
    {
        string path = Path.Combine(RepoRoot, "tests", "Fineage.Game.Tests", "Fixtures", "acis-cast-condition-goldens-pr-b.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var skillsJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot, "data", "skills.json")));
        var byId = skillsJson.RootElement.GetProperty("skills")
            .EnumerateArray()
            .ToDictionary(e => e.GetProperty("skillId").GetInt32());

        foreach (var entry in doc.RootElement.GetProperty("skills").EnumerateArray())
        {
            int sid = entry.GetProperty("skillId").GetInt32();
            Assert.True(byId.TryGetValue(sid, out var row), $"skill {sid} missing");
            entry.TryGetProperty("castConditionBlocks", out var expect);
            row.TryGetProperty("castConditionBlocks", out var got);
            if (expect.ValueKind == JsonValueKind.Undefined)
                expect = JsonDocument.Parse("[]").RootElement;
            if (got.ValueKind == JsonValueKind.Undefined)
                got = JsonDocument.Parse("[]").RootElement;
            AssertJsonEqual(expect, got, $"skill {sid} castConditionBlocks");
        }
    }

    [Fact]
    public void Volcano_olympiad_block_is_first_with_msg_1509_no_skill_name()
    {
        var skill = GameData.LoadDefault().Skills.Require(1419);
        Assert.True(skill.CastConditionBlocks.Count >= 2);
        Assert.Equal(SkillCastConditionRefusal.OlympiadSkillBlocked, skill.CastConditionBlocks[0].MsgId);
        Assert.False(skill.CastConditionBlocks[0].AddSkillName);
        Assert.Equal(SkillCastConditionBlock.DefaultMsgId, skill.CastConditionBlocks[1].MsgId);
        Assert.True(skill.CastConditionBlocks[1].AddSkillName);
    }

    [Fact]
    public void Item_skill_2078_has_inventory_full_block_msg_129()
    {
        var skill = GameData.LoadDefault().Skills.Require(2078);
        var invBlock = Assert.Single(skill.CastConditionBlocks, b => b.MsgId == SkillCastConditionRefusal.InventoryFull);
        Assert.Equal("and", invBlock.Condition.Op);
    }

    static void AssertJsonEqual(JsonElement expect, JsonElement got, string label)
    {
        string a = JsonSerializer.Serialize(expect, new JsonSerializerOptions { WriteIndented = false });
        string b = JsonSerializer.Serialize(got, new JsonSerializerOptions { WriteIndented = false });
        Assert.True(string.Equals(a, b, StringComparison.Ordinal), $"{label}: expected {a} got {b}");
    }
}
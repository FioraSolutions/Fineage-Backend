using System.Text.Json;
using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisCastConditionPrATests
{
    static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void Loaded_catalog_passes_castCondition_schema()
    {
        string skills = Path.Combine(RepoRoot, "data", SkillCatalog.FileName);
        var catalog = SkillCatalog.Load(skills);
        var errors = SkillCastConditionSchema.CollectValidationErrors(catalog.Skills);
        Assert.Empty(errors);
    }

    [Fact]
    public void Handwritten_goldens_match_skills_json()
    {
        string path = Path.Combine(RepoRoot, "tests", "Fineage.Game.Tests", "Fixtures", "acis-cast-condition-goldens-pr-a.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var skillsJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot, "data", "skills.json")));
        var byId = skillsJson.RootElement.GetProperty("skills")
            .EnumerateArray()
            .ToDictionary(e => e.GetProperty("skillId").GetInt32());

        foreach (var entry in doc.RootElement.GetProperty("skills").EnumerateArray())
        {
            int sid = entry.GetProperty("skillId").GetInt32();
            Assert.True(byId.TryGetValue(sid, out var row), $"skill {sid} missing");
            if (entry.TryGetProperty("usingKinds", out var expectUk) && expectUk.ValueKind != JsonValueKind.Null)
            {
                Assert.True(row.TryGetProperty("usingKinds", out var gotUk), $"skill {sid} usingKinds");
                AssertJsonEqual(expectUk, gotUk, $"skill {sid} usingKinds");
            }
            else if (row.TryGetProperty("usingKinds", out _))
            {
                Assert.Fail($"skill {sid} must not have usingKinds");
            }
            bool expectCc = entry.TryGetProperty("castCondition", out var expectCcEl)
                            && expectCcEl.ValueKind != JsonValueKind.Null;
            if (expectCc)
            {
                Assert.True(row.TryGetProperty("castConditionBlocks", out var gotBlocks)
                            && gotBlocks.ValueKind == JsonValueKind.Array
                            && gotBlocks.GetArrayLength() > 0,
                    $"skill {sid} expected castConditionBlocks");
                var gotCond = gotBlocks[0].GetProperty("condition");
                AssertJsonEqual(expectCcEl, gotCond, $"skill {sid} castCondition");
            }
            else if (row.TryGetProperty("castConditionBlocks", out var strayBlocks)
                     && strayBlocks.ValueKind == JsonValueKind.Array
                     && strayBlocks.GetArrayLength() > 0)
            {
                Assert.Fail($"skill {sid} must not have castConditionBlocks");
            }
        }
    }

    static void AssertJsonEqual(JsonElement expect, JsonElement got, string label)
    {
        string a = JsonSerializer.Serialize(expect, new JsonSerializerOptions { WriteIndented = false });
        string b = JsonSerializer.Serialize(got, new JsonSerializerOptions { WriteIndented = false });
        Assert.True(string.Equals(a, b, StringComparison.Ordinal), $"{label}: expected {a} got {b}");
    }
}
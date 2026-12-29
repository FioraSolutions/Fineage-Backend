using System.Text.Json;
using Fineage.Game;
using Fineage.Game.RequiredData;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// #1276 round 4: <c>coolTime</c> lives in ONE place, <c>levelData[].coolTimeMs</c> of skills.json, for every skill and level
/// (an absent Mobius <c>coolTime</c> is an explicit 0: Skill.java:250 <c>set.getInt("coolTime", 0)</c>). A missing value is
/// an error naming skill, level and file, never a silent "cast = hit".
/// </summary>
public sealed class SkillCoolTimeDataTests
{
    static string SkillsJsonPath()
    {
        string data = GameData.FindDataDirectory(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("data directory not found");
        return Path.Combine(data, SkillCatalog.FileName);
    }

    [Fact]
    public void Every_skill_and_level_in_skills_json_has_an_explicit_coolTimeMs()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(SkillsJsonPath()));
        int levels = 0;
        var missing = new List<string>();
        foreach (var skill in doc.RootElement.GetProperty("skills").EnumerateArray())
        {
            int id = skill.GetProperty("skillId").GetInt32();
            Assert.False(skill.TryGetProperty("hitTimeMs", out _), "skill " + id + " has a top-level hitTimeMs (per rank only)");
            int n = 0;
            foreach (var level in skill.GetProperty("levelData").EnumerateArray())
            {
                n++;
                levels++;
                if (!level.TryGetProperty("coolTimeMs", out var cool) || cool.ValueKind != JsonValueKind.Number || cool.GetInt32() < 0)
                    missing.Add(id + " level " + n + " coolTimeMs");
                if (!level.TryGetProperty("hitTimeMs", out var hit) || hit.ValueKind != JsonValueKind.Number || hit.GetInt32() < 0)
                    missing.Add(id + " level " + n + " hitTimeMs");
            }
        }
        Assert.True(levels > 7000, "skills.json should carry thousands of levels, got " + levels);
        Assert.True(missing.Count == 0, "levelData without coolTimeMs in skills.json: " + string.Join(", ", missing.Take(20)));
    }

    [Fact]
    public void Loaded_catalog_answers_coolTime_for_every_level()
    {
        var catalog = SkillCatalog.Load(SkillsJsonPath());
        foreach (var skill in catalog.Skills)
            for (int level = 1; level <= skill.MaxLevel; level++)
                Assert.True(skill.CoolTimeMsAt(level) >= 0);
    }

    [Theory]
    [InlineData(92, 1, 1200, 300)]  // Shield Stun: hit 1200 + cool 300 (Mobius 00092 / skills 00001-00099.xml)
    [InlineData(3, 1, 1080, 720)]   // Power Strike
    [InlineData(95, 1, 1604, 296)]  // Cripple
    [InlineData(2170, 1, 0, 1000)]  // Scroll: Cancel Sleep: an item skill with hit 0 and a cool of 1000
    public void Cool_time_matches_the_mobius_first_rank(int id, int level, int hit, int cool)
    {
        var skill = SkillCatalog.Load(SkillsJsonPath()).Require(id);
        Assert.Equal(hit, skill.HitTimeMsAt(level));
        Assert.Equal(cool, skill.CoolTimeMsAt(level));
    }

    [Fact]
    public void A_skill_without_any_coolTime_in_mobius_carries_an_explicit_zero()
    {
        var skill = SkillCatalog.Load(SkillsJsonPath()).Require(1177); // Wind Strike: no <coolTime> element
        Assert.Equal(0, skill.CoolTimeMsAt(1));
    }

    [Fact]
    public void A_level_without_coolTimeMs_is_an_error_naming_skill_level_and_file()
    {
        const string json = "{\"skills\":[{\"skillId\":9999,\"name\":\"X\",\"levels\":1,\"acisSkillType\":\"PDAM\",\"canBeReflected\":true,\"acisCastRange\":-1,\"levelData\":[{\"level\":1,\"hitTimeMs\":100}]}]}";
        var ex = Assert.ThrowsAny<Exception>(() => SkillCatalog.Parse(json, "skills.json"));
        Assert.Contains("9999", ex.Message);
        Assert.Contains("level 1", ex.Message);
        Assert.Contains("skills.json", ex.Message);
        Assert.Contains("coolTimeMs", ex.Message);
    }
}

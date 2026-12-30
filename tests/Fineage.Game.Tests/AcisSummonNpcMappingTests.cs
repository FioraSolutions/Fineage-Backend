using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisSummonNpcMappingTests
{
    static readonly string Root = AcisNpcImportTestsHelpers.RepoRoot();

    [Fact]
    public void Summon_skill_levels_use_same_npcIds_as_pinned_acis_skills()
    {
        var summons = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "data", "summons.json")));
        var skillsDir = Path.Combine(Root, "ref", "acis-382-stable", "data", "xml", "skills");
        var diffs = new List<string>();
        foreach (var summon in summons.RootElement.GetProperty("summons").EnumerateArray())
        {
            int skillId = summon.GetProperty("skillId").GetInt32();
            if (!TryLoadAcisSummonNpcs(skillsDir, skillId, out var acisNpcIds))
                continue;
            int levelIndex = 0;
            foreach (var level in summon.GetProperty("levels").EnumerateArray())
            {
                levelIndex++;
                int fineageNpc = level.GetProperty("npcId").GetInt32();
                if (levelIndex > acisNpcIds.Count)
                    break;
                int acisNpc = acisNpcIds[levelIndex - 1];
                if (fineageNpc != acisNpc)
                    diffs.Add($"skill {skillId} lv{levelIndex}: fineage {fineageNpc} acis {acisNpc}");
            }
        }

        Assert.Empty(diffs);
    }

    static bool TryLoadAcisSummonNpcs(string skillsDir, int skillId, out List<int> npcIds)
    {
        npcIds = [];
        foreach (var path in Directory.EnumerateFiles(skillsDir, "*.xml"))
        {
            var doc = XDocument.Load(path);
            var skill = doc.Descendants("skill").FirstOrDefault(e => (int?)e.Attribute("id") == skillId);
            if (skill is null)
                continue;

            var tables = skill
                .Elements("table")
                .ToDictionary(
                    t => (string)t.Attribute("name")!,
                    t => (t.Value ?? "")
                        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                        .Select(int.Parse)
                        .ToList());

            var set = skill.Elements("set").FirstOrDefault(e => (string?)e.Attribute("name") == "npcId");
            if (set is null)
                continue;

            string val = set.Attribute("val")!.Value;
            if (val.StartsWith('#'))
            {
                if (tables.TryGetValue(val, out var fromTable) && fromTable.Count > 0)
                {
                    npcIds.AddRange(fromTable);
                    return true;
                }

                continue;
            }

            if (!int.TryParse(val, out _))
                continue;

            if (tables.TryGetValue("#npcIds", out var levels) && levels.Count > 0)
            {
                npcIds.AddRange(levels);
                return true;
            }

            npcIds.Add(int.Parse(val));
            return true;
        }

        return false;
    }
}
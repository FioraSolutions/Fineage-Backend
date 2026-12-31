using System.Text.Json;
using System.Xml.Linq;
using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Charge-family gates vs pinned aCis XML — independent of <c>scripts/acis_condition_parse.py</c>.
/// </summary>
public sealed class AcisChargeFamilyGoldenTests
{
    static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    static string SkillsXmlDir => Path.Combine(RepoRoot, "ref", "acis-382-stable", "data", "xml", "skills");

    static string SkillsJson => Path.Combine(RepoRoot, "data", "skills.json");

    static IEnumerable<XElement> AllSkills() =>
        Directory.EnumerateFiles(SkillsXmlDir, "*.xml").SelectMany(f => XDocument.Load(f).Root!.Elements("skill"));

    static bool ChargeFamily(XElement skill) =>
        skill.Elements("set").Any(s =>
            (string?)s.Attribute("name") is "numCharges" or "maxCharges")
        || skill.Descendants("player").Any(p => p.Attribute("Charges") != null);

    static List<string> WeaponsAllowed(XElement skill)
    {
        var set = skill.Elements("set").FirstOrDefault(s => (string?)s.Attribute("name") == "weaponsAllowed");
        if (set?.Attribute("val")?.Value is not { } raw || string.IsNullOrWhiteSpace(raw))
            return [];
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(k => k.ToUpperInvariant()).ToList();
    }

    static int[]? ResolveChargesTable(XElement skill, string refName)
    {
        var tbl = skill.Elements("table").FirstOrDefault(t => (string?)t.Attribute("name") == refName.Trim());
        if (tbl?.Value is not { } text)
            return null;
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.Parse(s, System.Globalization.NumberStyles.Integer))
            .ToArray();
    }

    static object? CastConditionFromAcis(XElement skill)
    {
        var cond = skill.Elements("cond").FirstOrDefault(c => (string?)c.Attribute("msgId") == "113");
        if (cond == null)
            return null;
        return ParseNode(cond.Elements().Single());
    }

    static object ParseNode(XElement el)
    {
        if (el.Name.LocalName == "not")
            return new Dictionary<string, object?> { ["op"] = "not", ["item"] = ParseNode(el.Elements().Single()) };
        if (el.Name.LocalName == "and")
            return new Dictionary<string, object?> { ["op"] = "and", ["items"] = el.Elements().Select(ParseNode).ToArray() };
        if (el.Name.LocalName == "or")
            return new Dictionary<string, object?> { ["op"] = "or", ["items"] = el.Elements().Select(ParseNode).ToArray() };
        if (el.Name.LocalName == "player" && el.Attribute("Charges") is { } chargesAttr)
        {
            var resolved = ResolveChargesTable(skill: el.Ancestors("skill").First(), refName: chargesAttr.Value);
            if (resolved != null)
                return new Dictionary<string, object?> { ["op"] = "player", ["chargesByLevel"] = resolved };
            return new Dictionary<string, object?> { ["op"] = "player", ["charges"] = int.Parse(chargesAttr.Value) };
        }
        throw new InvalidOperationException($"unsupported aCis cond node {el.Name.LocalName}");
    }

    [Fact]
    public void Charge_family_list_includes_17_54_442_443()
    {
        var ids = AllSkills().Where(ChargeFamily).Select(s => (int)s.Attribute("id")!).Order().ToList();
        foreach (int expected in new[] { 17, 54, 442, 443, 8, 50 })
            Assert.Contains(expected, ids);
    }

    [Fact]
    public void Catalog_matches_acis_weapons_allowed_and_cond_for_charge_family()
    {
        Assert.True(File.Exists(SkillsJson));
        using var doc = JsonDocument.Parse(File.ReadAllText(SkillsJson));
        var byId = doc.RootElement.GetProperty("skills").EnumerateArray()
            .ToDictionary(r => r.GetProperty("skillId").GetInt32());

        foreach (var skill in AllSkills().Where(ChargeFamily))
        {
            int sid = (int)skill.Attribute("id")!;
            if (!byId.ContainsKey(sid))
                continue;

            var row = byId[sid];
            var expectKinds = WeaponsAllowed(skill);
            if (expectKinds.Count > 0)
            {
                Assert.True(row.TryGetProperty("usingKinds", out var uk));
                var kinds = uk.EnumerateArray().Select(e => e.GetString()!).Order().ToArray();
                Assert.Equal(expectKinds.Order().ToArray(), kinds);
            }

            var expectCond = CastConditionFromAcis(skill);
            if (expectCond == null)
            {
                Assert.False(row.TryGetProperty("castCondition", out _));
                continue;
            }

            Assert.True(row.TryGetProperty("castCondition", out var cc));
            using var expectDoc = JsonDocument.Parse(JsonSerializer.Serialize(expectCond));
            Assert.True(JsonElement.DeepEquals(expectDoc.RootElement, cc),
                $"skill {sid} castCondition mismatch acis vs catalog");
        }
    }
}
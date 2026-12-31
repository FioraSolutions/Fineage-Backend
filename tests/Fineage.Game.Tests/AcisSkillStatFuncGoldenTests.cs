using System.Xml.Linq;
using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>Goldens read pinned aCis skill XML directly (#1621 PR A); sync script is CI-only.</summary>
public sealed class AcisSkillStatFuncGoldenTests
{
    static readonly string Root = AcisNpcImportTestsHelpers.RepoRoot();
    static readonly string SkillsDir = Path.Combine(Root, "ref", "acis-382-stable", "data", "xml", "skills");

    [Fact]
    public void Weapon_mastery_141_keeps_BIGSWORD_and_BIGBLUNT_using_kinds_from_acis()
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(141, out var row));
        var func = row.Funcs.First(f => f.Stat == CombatStat.PAtk);
        Assert.Contains("BIGSWORD", func.Using!);
        Assert.Contains("BIGBLUNT", func.Using!);
    }

    [Theory]
    [InlineData(137, "rCrit", "basemul", 0.2, 3)]
    [InlineData(171, "regHp", "add", 2.5, 8)]
    [InlineData(294, "accCombat", "add", 3.0, 1)]
    public void Passive_row_matches_acis_xml(int skillId, string stat, string op, double firstValue, int levels)
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(skillId, out var row));
        Assert.Equal(levels, row.Levels);
        var xml = LoadAcisSkill(skillId);
        var tables = ParseTables(xml);
        var func = xml.Descendants().First(e => IsFuncTag(e.Name.LocalName));
        Assert.Equal(stat, StatXmlName(row.Funcs[0].Stat));
        Assert.Equal(op, OpJsonName(row.Funcs[0].Op));
        double xmlValue = ResolveVal(func.Attribute("val")?.Value, tables);
        Assert.Equal(firstValue, xmlValue, 3);
        Assert.Equal(firstValue, row.Funcs[0].Values[0], 3);

        if (skillId == 171)
            Assert.True(row.Funcs[0].Running);
        if (skillId == 294)
            Assert.Equal(true, row.Funcs[0].Night);
    }

    [Fact]
    public void Sync_acis_skill_stat_funcs_check_passes()
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/sync_acis_skill_stat_funcs.py --check",
            WorkingDirectory = Root,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(60_000);
        Assert.True(proc.ExitCode == 0, stdout + err);
    }

    static XElement LoadAcisSkill(int skillId)
    {
        foreach (var path in Directory.EnumerateFiles(SkillsDir, "*.xml"))
        {
            var doc = XDocument.Load(path);
            var sk = doc.Descendants("skill").FirstOrDefault(s => (int?)s.Attribute("id") == skillId);
            if (sk != null)
                return sk;
        }
        throw new InvalidOperationException($"skill {skillId} not in pinned aCis XML");
    }

    static Dictionary<string, string[]> ParseTables(XElement skill)
    {
        var tables = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var t in skill.Elements("table"))
        {
            string name = t.Attribute("name")?.Value ?? "";
            tables[name] = (t.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (name.StartsWith('#'))
                tables[name[1..]] = tables[name];
        }
        return tables;
    }

    static double ResolveVal(string? raw, IReadOnlyDictionary<string, string[]> tables)
    {
        raw ??= "";
        if (raw.StartsWith('#') && tables.TryGetValue(raw, out var row))
            return double.Parse(row[0], System.Globalization.CultureInfo.InvariantCulture);
        return double.Parse(raw, System.Globalization.CultureInfo.InvariantCulture);
    }

    static bool IsFuncTag(string tag) =>
        tag.Equals("add", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("sub", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("mul", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("set", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("basemul", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("subdiv", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("addmul", StringComparison.OrdinalIgnoreCase);

    static string StatXmlName(CombatStat stat) => stat switch
    {
        CombatStat.CritRate => "rCrit",
        CombatStat.Accuracy => "accCombat",
        CombatStat.RegHp => "regHp",
        _ => throw new InvalidOperationException($"unexpected stat {stat}")
    };

    static string OpJsonName(char op) => op switch
    {
        'b' => "basemul",
        'a' => "add",
        _ => throw new InvalidOperationException($"unexpected op {op}")
    };
}
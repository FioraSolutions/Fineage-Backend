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
    public void Weapon_mastery_141_matches_acis_unconditional_mul_and_add()
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(141, out var row));
        // ref/acis-382-stable/data/xml/skills/0100-0199.xml skill 141: mul 1.085 + add #pAtk (no &lt;using&gt; gate).
        var mul = Assert.Single(row.Funcs, f => f.Stat == CombatStat.PAtk && f.Op == 'm');
        var add = Assert.Single(row.Funcs, f => f.Stat == CombatStat.PAtk && f.Op == 'a');
        Assert.Equal(1.085, mul.ValueAt(1), 3);
        Assert.Equal(2, add.ValueAt(1), 3);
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
        var funcEl = FindStatFuncElement(xml, stat, op);
        var expectedStat = CombatStatFromXml(stat);
        var expectedOp = OpFromXml(op);
        var jsonFunc = Assert.Single(row.Funcs, f => f.Stat == expectedStat && f.Op == expectedOp);
        double xmlValue = ResolveVal(funcEl.Attribute("val")?.Value, tables);
        Assert.Equal(firstValue, xmlValue, 3);
        Assert.Equal(firstValue, jsonFunc.Values[0], 3);

        if (skillId == 171)
            Assert.True(jsonFunc.Running);
        if (skillId == 294)
            Assert.Equal(true, jsonFunc.Night);
    }

    [Theory]
    [InlineData(330, true)]
    [InlineData(331, true)]
    [InlineData(334, false)]
    public void Skill_mastery_rows_match_pinned_acis_xml(int skillId, bool passive)
    {
        var xml = LoadAcisSkill(skillId);
        var func = FindStatFuncElement(xml, "skillMastery", skillId is 334 ? "mul" : "add");
        string expectedOrder = skillId == 334 ? "0x30" : "0x40";
        Assert.Equal(expectedOrder, func.Attribute("order")?.Value?.ToLowerInvariant());
        if (passive)
        {
            var catalog = SkillStatEffectCatalog.LoadPassives();
            Assert.True(catalog.TryGet(skillId, out var row));
            var fn = Assert.Single(row.Funcs, f => f.Stat == CombatStat.SkillMastery);
            Assert.Equal('a', fn.Op);
            Assert.Equal(2, fn.ValueAt(1), 3);
        }
        else
        {
            var catalog = SkillStatEffectCatalog.LoadDefault();
            Assert.True(catalog.TryGet(skillId, out var row));
            var fn = Assert.Single(row.Funcs, f => f.Stat == CombatStat.SkillMastery);
            Assert.Equal('m', fn.Op);
            Assert.Equal(1.4, fn.ValueAt(1), 3);
            Assert.DoesNotContain(row.Funcs, f => f.Stat == CombatStat.SkillCriticalProbability);
        }
    }

    [Fact]
    public void Battle_roar_121_stat_row_matches_acis_max_hp_mul()
    {
        var catalog = SkillStatEffectCatalog.LoadDefault();
        Assert.True(catalog.TryGet(121, out var row));
        Assert.Equal(6, row.Levels);
        var mul = Assert.Single(row.Funcs, f => f.Stat == CombatStat.MaxHp && f.Op == 'm');
        Assert.Equal(1.1, mul.ValueAt(1), 3);
        Assert.Equal(48, mul.Order);
    }

    [Fact]
    public void Sync_acis_skill_stat_funcs_check_passes()
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/sync_acis_skill_stat_funcs.py --check --include-stat-effects",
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

    /// <summary>Stat func tags under <c>&lt;for&gt;</c> only — not skill metadata <c>&lt;set name="target"&gt;</c>.</summary>
    static XElement FindStatFuncElement(XElement skill, string stat, string op)
    {
        var fr = skill.Elements().FirstOrDefault(e => e.Name.LocalName == "for")
            ?? throw new InvalidOperationException($"skill {skill.Attribute("id")} has no <for>");
        foreach (var parent in new[] { fr }.Concat(fr.Elements().Where(e => e.Name.LocalName == "effect")))
        {
            foreach (var fn in parent.Elements())
            {
                if (!IsStatFuncTag(fn.Name.LocalName))
                    continue;
                if (string.Equals(fn.Attribute("stat")?.Value, stat, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(fn.Name.LocalName, op, StringComparison.OrdinalIgnoreCase))
                    return fn;
            }
        }

        throw new InvalidOperationException($"no <{op} stat=\"{stat}\"> under <for> in skill {skill.Attribute("id")}");
    }

    static double ResolveVal(string? raw, IReadOnlyDictionary<string, string[]> tables)
    {
        raw ??= "";
        if (raw.StartsWith('#') && tables.TryGetValue(raw, out var row))
            return double.Parse(row[0], System.Globalization.CultureInfo.InvariantCulture);
        return double.Parse(raw, System.Globalization.CultureInfo.InvariantCulture);
    }

    static bool IsStatFuncTag(string tag) =>
        tag.Equals("add", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("sub", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("mul", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("set", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("basemul", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("subdiv", StringComparison.OrdinalIgnoreCase)
        || tag.Equals("addmul", StringComparison.OrdinalIgnoreCase);

    static CombatStat CombatStatFromXml(string stat) => stat switch
    {
        "rCrit" => CombatStat.CritRate,
        "accCombat" => CombatStat.Accuracy,
        "regHp" => CombatStat.RegHp,
        _ => throw new InvalidOperationException($"unexpected stat {stat}")
    };

    static char OpFromXml(string op) => op switch
    {
        "basemul" => 'b',
        "add" => 'a',
        _ => throw new InvalidOperationException($"unexpected op {op}")
    };
}
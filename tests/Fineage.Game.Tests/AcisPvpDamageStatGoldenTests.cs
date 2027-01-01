using System.Text.Json;
using System.Xml.Linq;
using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>#1624 PR A1: PvP damage funcs read pinned aCis XML (sync script is CI-only).</summary>
public sealed class AcisPvpDamageStatGoldenTests
{
    static readonly string Root = AcisNpcImportTestsHelpers.RepoRoot();
    static readonly string SkillsDir = Path.Combine(Root, "ref", "acis-382-stable", "data", "xml", "skills");

    [Fact]
    public void Pvp_magical_passive_func_count_matches_pinned_acis_inventory()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "data", "skill-passives.json")));
        int count = doc.RootElement.GetProperty("skills").EnumerateArray().Count(row =>
            row.GetProperty("effects").EnumerateArray()
                .Any(e => e.GetProperty("stat").GetString() == "pvpMagicalDmg"));
        Assert.Equal(51, count);
    }

    [Theory]
    [InlineData(3013, "pvpMagicalDmg", "mul", 0x30, 1.0, 5)]
    [InlineData(3552, "pvpPhysDmg", "mul", 0x30, 1.05, 2)]
    public void Passive_pvp_row_matches_acis_xml(int skillId, string stat, string op, int order, double firstValue,
        int levels)
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(skillId, out var row));
        Assert.Equal(levels, row.Levels);
        var xml = LoadAcisSkill(skillId);
        var funcEl = FindStatFuncElement(xml, stat, op);
        Assert.Equal($"0x{order:x}", funcEl.Attribute("order")?.Value, ignoreCase: true);
        var tables = ParseTables(xml);
        double xmlValue = ResolveVal(funcEl.Attribute("val")?.Value, tables);
        Assert.Equal(firstValue, xmlValue, 3);

        var expectedStat = CombatStatFromJsonKey(stat);
        var jsonFunc = Assert.Single(row.Funcs, f => f.Stat == expectedStat && f.Op == 'm');
        Assert.Equal(firstValue, jsonFunc.Values[0], 3);
        Assert.Equal(order, jsonFunc.Order);
    }

    [Fact]
    public void Aura_flare_1231_ma_down_syncs_half_pvpMagicalDmg_on_active_catalog_row()
    {
        const int skillId = 1231;
        var catalog = SkillStatEffectCatalog.LoadDefault();
        Assert.True(catalog.TryGet(skillId, out var row));
        Assert.Equal(28, row.Levels);
        var xml = LoadAcisSkill(skillId);
        var funcEl = FindStatFuncElement(xml, "pvpMagicalDmg", "mul");
        Assert.Equal("0x30", funcEl.Attribute("order")?.Value?.ToLowerInvariant());
        var fn = Assert.Single(row.Funcs, f => f.Stat == CombatStat.PvpMagicalDmg && f.Op == 'm');
        Assert.Equal(0.5, fn.ValueAt(1), 3);
        Assert.Equal(0x30, fn.Order);
    }

    [Fact]
    public void Pvp_damage_sync_check_passes()
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/sync_acis_skill_stat_funcs.py --check --include-pvp-damage",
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

    static CombatStat CombatStatFromJsonKey(string stat) => stat switch
    {
        "pvpMagicalDmg" => CombatStat.PvpMagicalDmg,
        "pvpPhysDmg" => CombatStat.PvpPhysDmg,
        "pvpPhysSkillsDmg" => CombatStat.PvpPhysSkillDmg,
        _ => throw new InvalidOperationException($"unexpected {stat}")
    };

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
}
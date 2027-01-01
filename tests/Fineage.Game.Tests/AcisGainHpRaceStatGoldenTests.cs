using System.Xml.Linq;
using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>Pinned aCis goldens for #1624 A2 gainHp (→ healEffect) and NPC race pAtk/pDef passives.</summary>
public sealed class AcisGainHpRaceStatGoldenTests
{
    static readonly string Root = AcisNpcImportTestsHelpers.RepoRoot();
    static readonly string SkillsDir = Path.Combine(Root, "ref", "acis-382-stable", "data", "xml", "skills");

    [Theory]
    [InlineData(3238, 1.01)]
    [InlineData(3530, 1.04)]
    [InlineData(4226, 0.0)]
    public void Passive_gainHp_syncs_as_healEffect_mul(int skillId, double mul)
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(skillId, out var row));
        var func = Assert.Single(row.Funcs, f => f.Stat == CombatStat.HealEffect && f.Op == 'm');
        Assert.Equal(mul, func.ValueAt(1), 4);
        var xml = LoadAcisSkill(skillId);
        var fn = FindStatFuncElement(xml, "gainHp", "mul");
        Assert.Equal("0x30", fn.Attribute("order")?.Value?.ToLowerInvariant());
    }

    [Theory]
    [InlineData(4057, NpcRaceDamageCategory.Insects, 's', 15)]
    [InlineData(4060, NpcRaceDamageCategory.Monsters, 's', 15)]
    public void Jewel_weak_point_passives_use_npc_race_pDef(int skillId, NpcRaceDamageCategory cat, char op, double val)
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(skillId, out var row));
        var fn = Assert.Single(row.NpcRaceFuncs, f => f.Category == cat && !f.Attack);
        Assert.Equal(op, fn.Op);
        Assert.Equal(val, fn.ValueAt(1), 3);
        Assert.Empty(row.Funcs);
    }

    [Fact]
    public void Undead_skill_4416_syncs_pDef_mul_per_level()
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(4416, out var row));
        Assert.Equal(7, row.NpcRaceFuncs.Count(f => !f.Attack));
        var insects = Assert.Single(row.NpcRaceFuncs, f => f.Category == NpcRaceDamageCategory.Insects && !f.Attack);
        Assert.Equal('m', insects.Op);
        // aCis #pDefBugs table: 0.85 at skill level 12 (index 11).
        Assert.Equal(0.85, insects.Values[11], 3);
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

    static XElement FindStatFuncElement(XElement skill, string stat, string op)
    {
        var fr = skill.Elements().FirstOrDefault(e => e.Name.LocalName == "for")
            ?? throw new InvalidOperationException("no for");
        foreach (var parent in new[] { fr }.Concat(fr.Elements().Where(e => e.Name.LocalName == "effect")))
        {
            foreach (var fn in parent.Elements())
            {
                if (string.Equals(fn.Attribute("stat")?.Value, stat, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(fn.Name.LocalName, op, StringComparison.OrdinalIgnoreCase))
                    return fn;
            }
        }

        throw new InvalidOperationException($"missing <{op} stat=\"{stat}\">");
    }
}
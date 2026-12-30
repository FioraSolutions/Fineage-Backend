using System.Globalization;
using System.Xml.Linq;

namespace Fineage.QaBots.Oracle;

/// <summary>
/// Level-scoped skill definitions from pinned aCis Interlude C6 skill XML only
/// (<c>ref/acis-382-stable/data/xml/skills/</c>).
/// </summary>
public sealed class AcisSkillXmlIndex
{
    readonly Dictionary<int, XElement> _skillRoots = new();
    readonly string _skillsDir;

    public AcisSkillXmlIndex(string repoRoot)
    {
        _skillsDir = Path.Combine(repoRoot, "ref", "acis-382-stable", "data", "xml", "skills");
        if (!Directory.Exists(_skillsDir))
            throw new InvalidOperationException($"aCis skills directory missing: {_skillsDir}");
    }

    public AcisSkillDefinition Load(int skillId, int skillLevel)
    {
        XElement root = ResolveSkillRoot(skillId);
        int levels = int.Parse(root.Attribute("levels")?.Value ?? "1", CultureInfo.InvariantCulture);
        if (skillLevel < 1 || skillLevel > levels)
            throw new InvalidOperationException($"skill {skillId}: level {skillLevel} outside 1..{levels}");

        int idx = skillLevel - 1;
        string operateType = RequireSet(root, "operateType") ?? "OP_PASSIVE";
        string skillType = RequireSet(root, "skillType") ?? "PASSIVE";
        int mp = TableInt(root, "mpConsume", idx);
        if (mp == 0)
            mp = TableInt(root, "mpInitialConsume", idx);
        int reuseMs = ParseDurationMs(RequireSet(root, "reuseDelay"));
        string? weapons = RequireSet(root, "weaponsAllowed");
        bool hasEffect = root.Elements().Any(e => e.Name.LocalName is "for" or "effect");
        foreach (var ench in root.Elements().Where(e => e.Name.LocalName.StartsWith("enchant", StringComparison.Ordinal)))
        {
            if (ench.Elements().Any(e => e.Name.LocalName == "effect"))
                hasEffect = true;
        }

        return new AcisSkillDefinition(
            skillId,
            skillLevel,
            root.Attribute("name")?.Value ?? $"Skill{skillId}",
            operateType,
            skillType,
            mp,
            reuseMs,
            weapons,
            hasEffect);
    }

    XElement ResolveSkillRoot(int skillId)
    {
        if (_skillRoots.TryGetValue(skillId, out var cached))
            return cached;
        string bucket = $"{skillId / 100 * 100:D4}-{skillId / 100 * 100 + 99:D4}";
        string path = Path.Combine(_skillsDir, $"{bucket}.xml");
        if (!File.Exists(path))
            throw new InvalidOperationException($"aCis skill file missing for id {skillId}: {path}");
        var doc = XDocument.Load(path);
        foreach (var skill in doc.Root?.Elements() ?? [])
        {
            if (skill.Name.LocalName != "skill")
                continue;
            int id = int.Parse(skill.Attribute("id")!.Value, CultureInfo.InvariantCulture);
            if (!_skillRoots.ContainsKey(id))
                _skillRoots[id] = skill;
        }

        if (!_skillRoots.TryGetValue(skillId, out var root))
            throw new InvalidOperationException($"skill {skillId} not found in {path}");
        return root;
    }

    static string? RequireSet(XElement skill, string name)
    {
        foreach (var set in skill.Elements())
        {
            if (set.Name.LocalName == "set" && set.Attribute("name")?.Value == name)
                return set.Attribute("val")?.Value;
        }

        return null;
    }

    static int TableInt(XElement skill, string tableName, int index)
    {
        foreach (var table in skill.Elements())
        {
            if (table.Name.LocalName != "table" || table.Attribute("name")?.Value != tableName)
                continue;
            string[] parts = (table.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return 0;
            if (parts.Length == 1)
                return ParseInt(parts[0]);
            if (index >= parts.Length)
                return ParseInt(parts[^1]);
            return ParseInt(parts[index]);
        }

        string? direct = RequireSet(skill, tableName);
        if (direct != null && direct.StartsWith('#'))
        {
            string refName = direct;
            return TableInt(skill, refName, index);
        }

        return ParseInt(direct);
    }

    static int ParseInt(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.StartsWith('#'))
            return 0;
        double v = double.Parse(text, CultureInfo.InvariantCulture);
        return (int)Math.Round(v);
    }

    static int ParseDurationMs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms))
            return ms;
        return 0;
    }
}

public sealed record AcisSkillDefinition(
    int SkillId,
    int SkillLevel,
    string Name,
    string OperateType,
    string SkillType,
    int MpConsume,
    int ReuseDelayMs,
    string? WeaponsAllowed,
    bool HasEffectElement)
{
    public bool IsActive => OperateType.Equals("OP_ACTIVE", StringComparison.OrdinalIgnoreCase);

    public bool IsOffensive => SkillType is "PDAM" or "MDAM" or "DEBUFF" or "DOT" or "BLEED" or "POISON";

    public bool IsBuff => SkillType is "BUFF" or "HEAL" or "HOT" or "MANAHEAL" or "COMBATPOINTHEAL";
}
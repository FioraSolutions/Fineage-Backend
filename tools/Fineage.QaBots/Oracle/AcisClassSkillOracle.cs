using System.Globalization;
using System.Xml.Linq;
using Fineage.Accounts;

namespace Fineage.QaBots.Oracle;

/// <summary>
/// Class starting / level skills from aCis <c>data/xml/classes/*.xml</c> only — not Fineage JSON trees.
/// </summary>
public sealed class AcisClassSkillOracle
{
    public static readonly (int ClassId, int Race, string File)[] StarterClasses =
    [
        (HumanClasses.Fighter, HumanClasses.RaceHuman, "humanFighter.xml"),
        (HumanClasses.Mystic, HumanClasses.RaceHuman, "humanMystic.xml"),
        (18, 1, "elvenFighter.xml"),
        (25, 1, "elvenMystic.xml"),
        (31, 2, "darkFighter.xml"),
        (38, 2, "darkMystic.xml"),
        (44, 3, "orcFighter.xml"),
        (49, 3, "orcMystic.xml"),
        (53, 4, "dwarfFighter.xml"),
    ];

    readonly string _classesDir;
    readonly AcisSkillXmlIndex _skills;

    public AcisClassSkillOracle(string repoRoot)
    {
        _classesDir = Path.Combine(repoRoot, "ref", "acis-382-stable", "data", "xml", "classes");
        if (!Directory.Exists(_classesDir))
            throw new InvalidOperationException($"aCis classes directory missing: {_classesDir}");
        _skills = new AcisSkillXmlIndex(repoRoot);
    }

    public static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir, "Fineage.Backend.slnx")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Fineage.Backend.slnx not found.");
    }

    public IReadOnlyList<AcisClassSkillGrant> GrantsAtLevel(int classId, int playerLevel)
    {
        string path = ResolveClassFile(classId);
        var doc = XDocument.Load(path);
        var classNode = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "class")
            ?? throw new InvalidOperationException($"no <class> in {path}");
        var skills = classNode.Elements().FirstOrDefault(e => e.Name.LocalName == "skills")
            ?? throw new InvalidOperationException($"no <skills> in {path}");
        var byId = new Dictionary<int, AcisClassSkillGrant>();
        foreach (var row in skills.Elements().Where(e => e.Name.LocalName == "skill"))
        {
            int id = int.Parse(row.Attribute("id")!.Value, CultureInfo.InvariantCulture);
            int lvl = int.Parse(row.Attribute("lvl")!.Value, CultureInfo.InvariantCulture);
            int minLvl = int.Parse(row.Attribute("minLvl")!.Value, CultureInfo.InvariantCulture);
            if (minLvl > playerLevel)
                continue;
            if (byId.TryGetValue(id, out var prev) && prev.SkillLevel >= lvl)
                continue;
            byId[id] = new AcisClassSkillGrant(id, lvl, minLvl);
        }

        return byId.Values.OrderBy(g => g.SkillId).ToList();
    }

    public AcisSkillDefinition PickQaActiveSkill(int classId, int playerLevel) =>
        TryPickQaActiveSkill(classId, playerLevel, knownSkillLevels: null, preferredSkillId: null, out AcisSkillDefinition skill)
            ? skill
            : throw new InvalidOperationException(
                $"aCis: no active QA skill for class {classId} at player level {playerLevel}");

    /// <summary>
    /// Picks the first aCis active skill grant suitable for live verification.
    /// When <paramref name="knownSkillLevels"/> is set, only skills present on the character are considered
    /// (Fineage starter kits may diverge from aCis; see smoke-2a-mini).
    /// </summary>
    public bool TryPickQaActiveSkill(
        int classId,
        int playerLevel,
        IReadOnlyDictionary<int, int>? knownSkillLevels,
        int? preferredSkillId,
        out AcisSkillDefinition skill)
    {
        foreach (var grant in GrantsAtLevel(classId, playerLevel).OrderBy(g => g.MinLevel))
        {
            if (preferredSkillId is int wanted && grant.SkillId != wanted)
                continue;
            if (knownSkillLevels is not null && !knownSkillLevels.ContainsKey(grant.SkillId))
                continue;

            AcisSkillDefinition def;
            try
            {
                def = _skills.Load(grant.SkillId, grant.SkillLevel);
            }
            catch
            {
                continue;
            }

            if (!def.IsActive)
                continue;
            if (def.MpConsume <= 0 && def.SkillType is not ("BUFF" or "HEAL"))
                continue;
            if (def.SkillType is "PASSIVE" or "CONT")
                continue;
            skill = def;
            return true;
        }

        skill = default!;
        return false;
    }

    /// <summary>
    /// Picks an active offensive skill from the live <see cref="SkillList"/> snapshot (Fineage grants),
    /// loading metadata from aCis skill XML for MP/reuse verification.
    /// </summary>
    public IEnumerable<AcisSkillDefinition> EnumerateKnownActiveSkillsFromCharacter(
        IReadOnlyDictionary<int, int> knownSkillLevels,
        int? preferredSkillId = null)
    {
        foreach (var (skillId, skillLevel) in knownSkillLevels.OrderBy(kv => kv.Key))
        {
            if (preferredSkillId is int wanted && skillId != wanted)
                continue;

            AcisSkillDefinition def;
            try
            {
                def = _skills.Load(skillId, skillLevel);
            }
            catch
            {
                continue;
            }

            if (!def.IsActive)
                continue;
            if (def.MpConsume <= 0 && def.SkillType is not ("BUFF" or "HEAL" or "COMMON_CRAFT" or "DWARVEN_CRAFT"))
                continue;
            if (def.SkillType is "PASSIVE" or "CONT")
                continue;
            yield return def;
        }
    }

    public bool TryPickKnownActiveSkillFromCharacter(
        IReadOnlyDictionary<int, int> knownSkillLevels,
        int? preferredSkillId,
        out AcisSkillDefinition skill)
    {
        foreach (var def in EnumerateKnownActiveSkillsFromCharacter(knownSkillLevels, preferredSkillId))
        {
            skill = def;
            return true;
        }

        skill = default!;
        return false;
    }

    /// <summary>Bow shot (skill 56) for fighters without a bow equipped; only when aCis grants it at this level.</summary>
    public bool TryWeaponRefusalSkill(int classId, int playerLevel, out AcisSkillDefinition skill)
    {
        foreach (var grant in GrantsAtLevel(classId, playerLevel))
        {
            if (grant.SkillId != 56)
                continue;
            skill = _skills.Load(56, Math.Max(1, grant.SkillLevel));
            return true;
        }

        skill = default!;
        return false;
    }

    public IReadOnlyDictionary<int, int> ExpectedKnownSkillLevels(int classId, int playerLevel)
    {
        var map = new Dictionary<int, int>();
        foreach (var g in GrantsAtLevel(classId, playerLevel))
        {
            if (map.TryGetValue(g.SkillId, out int lvl) && lvl >= g.SkillLevel)
                continue;
            map[g.SkillId] = g.SkillLevel;
        }

        return map;
    }

    public AcisSkillMismatch? CompareKnownSkills(
        int classId,
        int playerLevel,
        IReadOnlyDictionary<int, int> observedSkillLevels)
    {
        var expected = ExpectedKnownSkillLevels(classId, playerLevel);
        var missing = new List<string>();
        var wrongLevel = new List<string>();
        foreach (var (id, lvl) in expected)
        {
            if (!observedSkillLevels.TryGetValue(id, out int seen))
                missing.Add($"{id}@>={lvl}");
            else if (seen < lvl)
                wrongLevel.Add($"{id}: expected>={lvl} saw={seen}");
        }

        if (missing.Count == 0 && wrongLevel.Count == 0)
            return null;
        return new AcisSkillMismatch(classId, playerLevel, missing, wrongLevel);
    }

    string ResolveClassFile(int classId) =>
        Path.Combine(_classesDir, StarterClasses.First(s => s.ClassId == classId).File);
}

public sealed record AcisClassSkillGrant(int SkillId, int SkillLevel, int MinLevel);

public sealed record AcisSkillMismatch(
    int ClassId,
    int PlayerLevel,
    IReadOnlyList<string> MissingSkills,
    IReadOnlyList<string> WrongLevels)
{
    public override string ToString() =>
        $"aCis vs Fineage skill list mismatch class={ClassId} level={PlayerLevel}: " +
        $"missing=[{string.Join(", ", MissingSkills)}] wrongLevel=[{string.Join(", ", WrongLevels)}]";
}
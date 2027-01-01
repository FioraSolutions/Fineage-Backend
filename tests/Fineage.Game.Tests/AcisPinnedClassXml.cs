using System.Globalization;
using System.Xml.Linq;

namespace Fineage.Game.Tests;

/// <summary>Parses pinned aCis <c>ref/acis-382-stable/data/xml/classes/*.xml</c> for parity tests.</summary>
internal static class AcisPinnedClassXml
{
    public static string RepoRoot() => AcisNpcImportTestsHelpers.RepoRoot();

    public static string ClassesDirectory =>
        Path.Combine(RepoRoot(), "ref", "acis-382-stable", "data", "xml", "classes");

    public readonly record struct ClassSkillRow(
        int SkillId,
        int Level,
        int GetLevel,
        bool AutoGet,
        bool LearnedByNpc,
        int LevelUpSp);

    public readonly record struct ClassTemplateRow(
        int ClassId,
        int Str,
        int Dex,
        int Con,
        int Int,
        int Wit,
        int Men,
        int PAtk,
        int PDef,
        int MAtk,
        int MDef,
        int RunSpeed,
        int WalkSpeed);

    public static IReadOnlyDictionary<int, IReadOnlyList<ClassSkillRow>> LoadSkillTrees()
    {
        var map = new Dictionary<int, IReadOnlyList<ClassSkillRow>>();
        foreach (string path in Directory.GetFiles(ClassesDirectory, "*.xml").OrderBy(static p => p))
        {
            foreach (var cls in XDocument.Load(path).Root?.Elements().Where(static e => e.Name.LocalName == "class") ??
                                [])
            {
                int? classId = null;
                foreach (var set in cls.Elements().Where(static e => e.Name.LocalName == "set"))
                {
                    var idAttr = set.Attribute("id");
                    if (idAttr != null)
                    {
                        classId = int.Parse(idAttr.Value, CultureInfo.InvariantCulture);
                        break;
                    }
                }

                if (classId is null)
                    continue;

                var skills = cls.Elements().FirstOrDefault(static e => e.Name.LocalName == "skills");
                if (skills is null)
                {
                    map[classId.Value] = [];
                    continue;
                }

                var rows = new List<ClassSkillRow>();
                foreach (var row in skills.Elements().Where(static e => e.Name.LocalName == "skill"))
                {
                    int skillId = int.Parse(row.Attribute("id")!.Value, CultureInfo.InvariantCulture);
                    int level = int.Parse(row.Attribute("lvl")!.Value, CultureInfo.InvariantCulture);
                    int cost = int.Parse(row.Attribute("cost")?.Value ?? "0", CultureInfo.InvariantCulture);
                    int minLvl = int.Parse(row.Attribute("minLvl")!.Value, CultureInfo.InvariantCulture);
                    bool autoGet = cost == 0;
                    rows.Add(new ClassSkillRow(skillId, level, minLvl, autoGet, !autoGet, cost));
                }

                rows.Sort(static (a, b) =>
                {
                    int c = a.SkillId.CompareTo(b.SkillId);
                    return c != 0 ? c : a.Level.CompareTo(b.Level);
                });
                map[classId.Value] = rows;
            }
        }

        if (map.Count < 80)
            throw new InvalidDataException($"expected many aCis class trees, got {map.Count}");
        return map;
    }

    public static IReadOnlyList<ClassTemplateRow> LoadClassTemplates()
    {
        var list = new List<ClassTemplateRow>();
        foreach (string path in Directory.GetFiles(ClassesDirectory, "*.xml").OrderBy(static p => p))
        {
            foreach (var cls in XDocument.Load(path).Root?.Elements().Where(static e => e.Name.LocalName == "class") ??
                                [])
            {
                int classId = -1;
                var stats = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var set in cls.Elements().Where(static e => e.Name.LocalName == "set"))
                {
                    var idAttr = set.Attribute("id");
                    if (idAttr != null)
                        classId = int.Parse(idAttr.Value, CultureInfo.InvariantCulture);
                    foreach (var attr in set.Attributes())
                    {
                        if (attr.Name.LocalName == "id")
                            continue;
                        if (int.TryParse(attr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                                out int val))
                            stats[attr.Name.LocalName] = val;
                    }
                }

                if (classId < 0)
                    continue;
                list.Add(new ClassTemplateRow(
                    classId,
                    stats["str"],
                    stats["dex"],
                    stats["con"],
                    stats["int"],
                    stats["wit"],
                    stats["men"],
                    stats["pAtk"],
                    stats["pDef"],
                    stats["mAtk"],
                    stats["mDef"],
                    stats["runSpd"],
                    stats["walkSpd"]));
            }
        }

        list.Sort(static (a, b) => a.ClassId.CompareTo(b.ClassId));
        return list;
    }
}
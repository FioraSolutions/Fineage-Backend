using Fineage.Game;
using Fineage.Game.Skills;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>
/// Class skill-tree rows in data/skill-trees.json must match pinned aCis
/// <c>ref/acis-382-stable/data/xml/classes/*.xml</c> for every skill the XML declares.
/// Extra JSON-only rows (not in aCis) are allowed so existing characters keep learned skills valid.
/// </summary>
public sealed class AcisSkillTreeParityTests
{
    static readonly IReadOnlyDictionary<int, IReadOnlyList<AcisPinnedClassXml.ClassSkillRow>> Acis =
        AcisPinnedClassXml.LoadSkillTrees();

    [Fact]
    public void Every_acis_class_skill_row_matches_committed_skill_trees_json()
    {
        var trees = GameData.LoadDefault().SkillTrees;
        var mismatches = new List<string>();

        foreach (var (classId, expected) in Acis.OrderBy(static e => e.Key))
        {
            var tree = trees.FindClass(classId);
            if (tree is null)
            {
                mismatches.Add($"class {classId} missing from skill-trees.json");
                continue;
            }

            var got = tree.Skills.ToDictionary(static s => (s.SkillId, s.Level));
            foreach (var row in expected)
            {
                var key = (row.SkillId, row.Level);
                if (!got.TryGetValue(key, out var entry))
                {
                    mismatches.Add($"class {classId} missing aCis skill {key.SkillId} lv{key.Level}");
                    continue;
                }

                if (entry.GetLevel != row.GetLevel)
                    mismatches.Add(
                        $"class {classId} {key.SkillId} lv{key.Level} getLevel {entry.GetLevel} != aCis {row.GetLevel}");
                if (entry.AutoGet != row.AutoGet)
                    mismatches.Add(
                        $"class {classId} {key.SkillId} lv{key.Level} autoGet {entry.AutoGet} != aCis {row.AutoGet}");
                if (entry.LearnedByNpc != row.LearnedByNpc)
                    mismatches.Add(
                        $"class {classId} {key.SkillId} lv{key.Level} learnedByNpc {entry.LearnedByNpc} != aCis {row.LearnedByNpc}");
                if (entry.LevelUpSp != row.LevelUpSp)
                    mismatches.Add(
                        $"class {classId} {key.SkillId} lv{key.Level} sp {entry.LevelUpSp} != aCis {row.LevelUpSp}");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches.Take(25)));
    }

    [Fact]
    public void Warsmith_mass_scorcher_lv1_matches_dwarf_fighter_xml()
    {
        // ref/acis-382-stable/data/xml/classes/dwarfFighter.xml — Warsmith (class 57), skill 299 lvl 1
        var tree = GameData.LoadDefault().SkillTrees.FindClass(57)!;
        var row = tree.Skills.First(s => s.SkillId == 299 && s.Level == 1);
        Assert.Equal(58, row.GetLevel);
        Assert.Equal(800000, row.LevelUpSp);
    }

    [Fact]
    public void Preserved_non_acis_rows_remain_for_backward_compatibility()
    {
        var catalog = GameData.LoadDefault().SkillTrees;
        var acisKeys = new HashSet<(int ClassId, int SkillId, int Level)>();
        foreach (var (classId, rows) in Acis)
        {
            foreach (var row in rows)
                acisKeys.Add((classId, row.SkillId, row.Level));
        }

        int extras = 0;
        foreach (var tree in catalog.Trees)
        {
            foreach (var row in tree.Skills)
            {
                if (!acisKeys.Contains((tree.ClassId, row.SkillId, row.Level)))
                    extras++;
            }
        }

        Assert.Equal(49, extras);
    }
}
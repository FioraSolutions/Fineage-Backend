using System.Text.Json;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Xunit;

// Mobius-vs-aCis cast usingKinds drift: Fixtures/acis-cast-usingKinds-mobius-drift.json (shared with Game parity tests).

namespace Fineage.Zone.Tests;

/// <summary>
/// data/skill-combat.json rows for the audited class families must match the Mobius CT_0 Interlude
/// snapshot (generated from XML tables, including a fallback to a #power table when the skill omits
/// a &lt;power&gt; element). Cast range is only compared when Mobius publishes one, so Fineage AoE
/// sentinels of -1 are not forced to 0. Weapon cast gates (<c>usingKinds</c>) follow pinned aCis
/// <c>weaponsAllowed</c> via skills.json, not the legacy Mobius snapshot, when they differ.
/// </summary>
public sealed class SkillCombatParityTests
{
    sealed class Row
    {
        public int SkillId { get; set; }
        public int Levels { get; set; }
        public bool Magic { get; set; }
        public double[] Power { get; set; } = [];
        public int[] MpConsume { get; set; } = [];
        public int[] MpInitialConsume { get; set; } = [];
        public int HitTimeMs { get; set; }
        public int CoolTimeMs { get; set; }
        public int ReuseDelayMs { get; set; }
        public int? CastRange { get; set; }
        public int? EffectRange { get; set; }
        public string[]? UsingKinds { get; set; }
        public int[]? MagicLevel { get; set; }
        public bool OverHit { get; set; }
    }

    sealed class FileDto
    {
        public List<Row>? Skills { get; set; }
    }

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    static HashSet<int> LoadAcisCastUsingKindsMobiusDriftSkillIds()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "acis-cast-usingKinds-mobius-drift.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var ids = new HashSet<int>();
        foreach (var row in doc.RootElement.GetProperty("skills").EnumerateArray())
            ids.Add(row.GetProperty("skillId").GetInt32());
        return ids;
    }

    [Fact]
    public void Skill_combat_catalog_matches_generated_mobius_snapshot()
    {
        string snapPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "skill-combat-snapshot.json");
        Assert.True(File.Exists(snapPath), snapPath);
        var snapshot = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(snapPath), JsonOptions)?.Skills
            ?? throw new InvalidDataException("empty snapshot");
        Assert.NotEmpty(snapshot);

        var catalog = SkillCombatCatalog.LoadDefault();
        var skillsPath = TeleportCatalog.FindFile(SkillCatalog.FileName)
            ?? throw new InvalidOperationException("skills.json");
        var defs = SkillCatalog.Load(skillsPath);
        var mismatches = new List<string>();
        var acisUsingKindsDrift = LoadAcisCastUsingKindsMobiusDriftSkillIds();

        foreach (var row in snapshot)
        {
            if (!catalog.TryGet(row.SkillId, out var got))
            {
                mismatches.Add($"skill {row.SkillId} missing from skill-combat.json");
                continue;
            }

            if (got.Levels != row.Levels)
                mismatches.Add($"{row.SkillId} levels {got.Levels} != {row.Levels}");
            if (got.Magic != row.Magic)
                mismatches.Add($"{row.SkillId} magic {got.Magic} != {row.Magic}");
            if (got.ReuseDelayMs != row.ReuseDelayMs)
                mismatches.Add($"{row.SkillId} reuseDelayMs {got.ReuseDelayMs} != {row.ReuseDelayMs}");
            if (row.CastRange is int cast && got.CastRange != cast)
                mismatches.Add($"{row.SkillId} castRange {got.CastRange} != {cast}");
            if (row.EffectRange is int effect && got.EffectRange != effect)
                mismatches.Add($"{row.SkillId} effectRange {got.EffectRange} != {effect}");

            if (defs.Find(row.SkillId) is { } skillDef and not { CastConditionBlocks.Count: > 0 })
            {
                var gotKinds = got.UsingKinds;
                string[] wantKinds;
                if (skillDef.UsingKinds is { Length: > 0 } fromAcis)
                    wantKinds = fromAcis;
                else if (acisUsingKindsDrift.Contains(row.SkillId))
                {
                    wantKinds = [];
                }
                else
                    wantKinds = row.UsingKinds ?? [];

                if (acisUsingKindsDrift.Contains(row.SkillId) && wantKinds.Length == 0)
                {
                    if (gotKinds.Length != 0)
                        mismatches.Add($"{row.SkillId} usingKinds [{string.Join(",", gotKinds)}] != [] (aCis: no weaponsAllowed)");
                }
                else if (!gotKinds.SequenceEqual(wantKinds))
                {
                    mismatches.Add($"{row.SkillId} usingKinds [{string.Join(",", gotKinds)}] != [{string.Join(",", wantKinds)}]");
                }
            }

            CompareDoubles(mismatches, row.SkillId, "power", got.Power, row.Power);
            CompareInts(mismatches, row.SkillId, "mpConsume", got.MpConsume, row.MpConsume);
            CompareInts(mismatches, row.SkillId, "mpInitialConsume", got.MpInitialConsume, row.MpInitialConsume);
            if (row.MagicLevel is { Length: > 0 })
                CompareInts(mismatches, row.SkillId, "magicLevel", got.MagicLevel, row.MagicLevel);
        }

        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches.Take(20)));
    }

    static void CompareInts(List<string> mismatches, int skillId, string field, int[] got, int[] want)
    {
        if (got.Length != want.Length || !got.SequenceEqual(want))
            mismatches.Add($"{skillId} {field} mismatch");
    }

    static void CompareDoubles(List<string> mismatches, int skillId, string field, double[] got, double[] want)
    {
        if (got.Length != want.Length)
        {
            mismatches.Add($"{skillId} {field} length {got.Length} != {want.Length}");
            return;
        }
        for (int i = 0; i < want.Length; i++)
        {
            if (Math.Abs(got[i] - want[i]) > 0.001)
            {
                mismatches.Add($"{skillId} {field}[{i}] {got[i]} != {want[i]}");
                return;
            }
        }
    }

    /// <summary>
    /// #1276 round 5: skills.json levelData is the ONE source of hit/cool time. skill-combat.json, npc-ai-support.json and
    /// item-skills.json store none (their loaders refuse it), and every skill they cast has a skills.json template whose every
    /// rank answers HitTimeMsAt / CoolTimeMsAt (the Mobius per-rank values are pinned by the npc-data-check CI step
    /// sync_skill_defs_from_mobius.py --cast-times --check against the pinned datapack).
    /// </summary>
    [Fact]
    public void Combat_and_npc_support_skills_have_a_skills_json_template_answering_hit_and_cool_for_every_rank_and_no_other_catalog_stores_them()
    {
        var defs = SkillCatalog.Load(TeleportCatalog.FindFile(SkillCatalog.FileName) ?? throw new InvalidOperationException("skills.json"));
        var missing = new List<string>();
        int ranks = 0;
        foreach (var name in new[] { "skill-combat.json", "npc-ai-support.json", "item-skills.json" })
        {
            string path = TeleportCatalog.FindFile(name) ?? throw new InvalidOperationException(name);
            string raw = File.ReadAllText(path);
            Assert.DoesNotContain("\"hitTimeMs\"", raw);
            Assert.DoesNotContain("\"coolTimeMs\"", raw);
        }
        foreach (var row in SkillCombatCatalog.LoadDefault().All)
        {
            var def = defs.Find(row.SkillId);
            if (def == null)
            {
                missing.Add(row.SkillId + " (skill-combat.json)");
                continue;
            }
            for (int level = 1; level <= row.Levels; level++, ranks++)
            {
                Assert.True(def.HitTimeMsAt(level) >= 0);
                Assert.True(def.CoolTimeMsAt(level) >= 0);
            }
        }
        foreach (var (npcId, row) in NpcAiSupportCatalog.LoadDefault().ById)
        {
            foreach (var list in new[] { row.Heal, row.Buff, row.Debuff, row.Immobilize, row.Silence, row.Suicide })
            {
                foreach (var skill in list ?? Array.Empty<NpcAiSupportSkill>())
                {
                    var def = defs.Find(skill.SkillId);
                    if (def == null)
                    {
                        missing.Add(skill.SkillId + " (npc-ai-support.json, npc " + npcId + ")");
                        continue;
                    }
                    Assert.True(def.HitTimeMsAt(skill.Level) >= 0);
                    Assert.True(def.CoolTimeMsAt(skill.Level) >= 0);
                    ranks++;
                }
            }
        }
        Assert.True(missing.Count == 0, "combat skills without a skills.json template: " + string.Join(", ", missing.Take(20)));
        Assert.True(ranks > 2000, "expected every combat rank, got " + ranks);
    }
}

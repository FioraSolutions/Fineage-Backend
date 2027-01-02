using System.Text.Json;
using Fineage.Game.Services;

namespace Fineage.Zone.Combat;

public enum SkillDamageKind { Physical, Magical, Blow, Energy }

public enum BlowEffect { FatalBlow, Backstab }

/// <summary>One Mobius attack skill: per-level power/MP, reuse. Hit/cool time come from the skills.json template (one source, #1276).</summary>
public sealed record SkillCombatData(
    int SkillId, string Name, int Levels, SkillDamageKind Kind, bool Magic,
    double[] Power, int[] MpConsume, int[] MpInitialConsume,
    int ReuseDelayMs, int CastRange, int BaseCritRate)
{
    /// <summary>Mobius blow effect: FatalBlow (any side) or Backstab (not from the front); null = not a modelled blow.</summary>
    public BlowEffect? Blow { get; init; }
    /// <summary>Mobius <c>blowChance</c> (%), scaled by DEX bonus and position.</summary>
    public int BlowChance { get; init; }
    /// <summary>aCis <c>lethal2</c> (full strike) / <c>lethal1</c> (half strike), per-mille base before <c>calcLethal</c>.</summary>
    public int FullLethal { get; init; }
    public int HalfLethal { get; init; }
    public int[] FullLethalByLevel { get; init; } = [];
    public int[] HalfLethalByLevel { get; init; } = [];
    public int[] MagicLevel { get; init; } = [];
    /// <summary>Mobius <c>&lt;conditions&gt;&lt;using kind=..&gt;</c> (weapon/armor kinds, any matches); empty = no condition.</summary>
    public string[] UsingKinds { get; init; } = [];
    /// <summary>Mobius effectRange (escape range at launch); 0 = use CastRange.</summary>
    public int EffectRange { get; init; }
    /// <summary>aCis <c>SSBoost</c> multiplier on skill power when soulshot is active (0 = none).</summary>
    public float SsBoost { get; init; }
    /// <summary>Mobius skill XML <c>overHit</c>: excess finishing damage can grant bonus EXP on kill.</summary>
    public bool OverHit { get; init; }
    /// <summary>Mobius skill magicLevel at <paramref name="level"/>; 0 when the catalog row has no table.</summary>
    public int MagicLevelAt(int level) => MagicLevel.Length == 0 ? 0 : At(MagicLevel, level);
    public int FullLethalAt(int level) => FullLethalByLevel.Length == 0 ? FullLethal : At(FullLethalByLevel, level);
    public int HalfLethalAt(int level) => HalfLethalByLevel.Length == 0 ? HalfLethal : At(HalfLethalByLevel, level);

    static T At<T>(T[] a, int level) => a[Math.Clamp(level, 1, a.Length) - 1];
    public double PowerAt(int level) => Power.Length == 0 ? 0 : At(Power, level);
    public int MpAt(int level) => MpConsume.Length == 0 ? 0 : At(MpConsume, level);
    public int MpInitialAt(int level) => MpInitialConsume.Length == 0 ? 0 : At(MpInitialConsume, level);
    public bool IsPhysical => Kind != SkillDamageKind.Magical;
}

/// <summary>Loads <c>data/skill-combat.json</c> (Mobius attack skills).</summary>
public sealed class SkillCombatCatalog
{
    public const string FileName = "skill-combat.json";
    readonly Dictionary<int, SkillCombatData> _byId;
    SkillCombatCatalog(Dictionary<int, SkillCombatData> byId) => _byId = byId;
    public static readonly SkillCombatCatalog Empty = new([]);
    public int Count => _byId.Count;

    /// <summary>Every combat row (tests / data checks).</summary>
    public IEnumerable<SkillCombatData> All => _byId.Values;
    public bool TryGet(int skillId, out SkillCombatData data) => _byId.TryGetValue(skillId, out data!);

    public static SkillCombatCatalog LoadDefault()
    {
        var path = TeleportCatalog.FindFile(FileName);
        return path == null ? Empty : Parse(File.ReadAllText(path));
    }

    public static SkillCombatCatalog Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var byId = new Dictionary<int, SkillCombatData>();
        foreach (var r in doc.RootElement.GetProperty("skills").EnumerateArray())
        {
            var kind = (r.GetProperty("kind").GetString() ?? "") switch
            {
                "magical" => SkillDamageKind.Magical,
                "blow" => SkillDamageKind.Blow,
                "energy" => SkillDamageKind.Energy,
                _ => SkillDamageKind.Physical
            };
            int id = r.GetProperty("skillId").GetInt32();
            if (r.TryGetProperty("hitTimeMs", out _) || r.TryGetProperty("coolTimeMs", out _))
                throw new InvalidDataException(
                    $"skill-combat.json skill {id} stores hitTimeMs/coolTimeMs; they live only in skills.json levelData (sync_skill_defs_from_mobius.py --cast-times).");
            byId[id] = new SkillCombatData(
                id,
                r.GetProperty("name").GetString() ?? "",
                r.GetProperty("levels").GetInt32(),
                kind,
                r.GetProperty("magic").GetBoolean(),
                r.GetProperty("power").EnumerateArray().Select(v => v.GetDouble()).ToArray(),
                r.GetProperty("mpConsume").EnumerateArray().Select(v => v.GetInt32()).ToArray(),
                r.GetProperty("mpInitialConsume").EnumerateArray().Select(v => v.GetInt32()).ToArray(),
                r.GetProperty("reuseDelayMs").GetInt32(),
                r.GetProperty("castRange").GetInt32(),
                r.GetProperty("baseCritRate").GetInt32())
            {
                Blow = r.TryGetProperty("blowEffect", out var be)
                    ? be.GetString() == "backstab" ? BlowEffect.Backstab : BlowEffect.FatalBlow
                    : null,
                BlowChance = r.TryGetProperty("blowChance", out var bc) ? bc.GetInt32() : 0,
                FullLethal = ReadScalarOrFirst(r, "fullLethal"),
                HalfLethal = ReadScalarOrFirst(r, "halfLethal"),
                FullLethalByLevel = ReadIntArrayIfMulti(r, "fullLethal"),
                HalfLethalByLevel = ReadIntArrayIfMulti(r, "halfLethal"),
                EffectRange = r.TryGetProperty("effectRange", out var er) ? er.GetInt32() : 0,
                UsingKinds = r.TryGetProperty("usingKinds", out var uk) ? uk.EnumerateArray().Select(v => v.GetString() ?? "").ToArray() : [],
                MagicLevel = r.TryGetProperty("magicLevel", out var ml) ? ml.EnumerateArray().Select(v => v.GetInt32()).ToArray() : [],
                SsBoost = r.TryGetProperty("ssBoost", out var sb) ? (float)sb.GetDouble() : 0f,
                OverHit = r.TryGetProperty("overHit", out var oh) && oh.GetBoolean()
            };
            Validate(byId[id]);
        }
        return new SkillCombatCatalog(byId);
    }

    /// <summary>
    /// A blow row without the numbers the Mobius FatalBlow / Backstab handler reads is not a blow this server can
    /// compute: <c>calcBlowSuccess</c> needs <c>blowChance</c>, <c>calcBlowDamage</c> needs the per-level power, and
    /// the effect kind picks which of the two formulae runs. Refuse the row naming the skill instead of silently
    /// dealing 1 damage (a zero power) or always missing (a zero chance).
    /// </summary>
    static int ReadScalarOrFirst(JsonElement row, string prop)
    {
        if (!row.TryGetProperty(prop, out var el))
            return 0;
        return el.ValueKind == JsonValueKind.Array
            ? el.EnumerateArray().FirstOrDefault().GetInt32()
            : el.GetInt32();
    }

    static int[] ReadIntArrayIfMulti(JsonElement row, string prop)
    {
        if (!row.TryGetProperty(prop, out var el) || el.ValueKind != JsonValueKind.Array)
            return [];
        var a = el.EnumerateArray().Select(v => v.GetInt32()).ToArray();
        return a.Length > 1 ? a : [];
    }

    static void Validate(SkillCombatData data)
    {
        if (data.Kind != SkillDamageKind.Blow)
            return;
        if (data.Blow is null)
            throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill,
                data.SkillId, $"blow skill '{data.Name}' has no blowEffect (fatalBlow / backstab) in {FileName}");
        if (data.BlowChance <= 0)
            throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill,
                data.SkillId, $"blow skill '{data.Name}' has blowChance={data.BlowChance} in {FileName}; calcBlowSuccess needs the Mobius value");
        if (data.Power.Length < Math.Max(1, data.Levels))
            throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill,
                data.SkillId, $"blow skill '{data.Name}' has {data.Power.Length} power rows for {data.Levels} levels in {FileName}");
        for (int level = 1; level <= data.Levels; level++)
        {
            if (data.PowerAt(level) <= 0)
                throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill,
                    data.SkillId, $"blow skill '{data.Name}' level {level} has power={data.PowerAt(level)} in {FileName}");
        }
    }
}

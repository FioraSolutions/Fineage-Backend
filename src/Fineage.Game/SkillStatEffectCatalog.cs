using Fineage.Game;
using System.Collections.Concurrent;
using System.Text.Json;
using Fineage.Game.Services;

namespace Fineage.Game;

/// <summary>One abnormal/skill row used when folding combat stat funcs (Zone maps <c>ZoneAbnormalEntry</c> here).</summary>
public readonly record struct SkillStatSource(int SkillId, int SkillLevel, int AbnormalValue);

/// <summary>Loads <c>data/skill-stat-effects.json</c> / <c>skill-passives.json</c> (Mobius skill &lt;for&gt; funcs).</summary>
public sealed class SkillStatEffectCatalog
{
    public const string FileName = "skill-stat-effects.json";
    public const string PassivesFileName = "skill-passives.json";

    static readonly Dictionary<string, CombatStat> StatNames = new(StringComparer.Ordinal)
    {
        ["pAtk"] = CombatStat.PAtk,
        ["pDef"] = CombatStat.PDef,
        ["mAtk"] = CombatStat.MAtk,
        ["mDef"] = CombatStat.MDef,
        ["pAtkSpd"] = CombatStat.PAtkSpd,
        ["mAtkSpd"] = CombatStat.MAtkSpd,
        ["accCombat"] = CombatStat.Accuracy,
        ["rEvas"] = CombatStat.Evasion,
        ["critRate"] = CombatStat.CritRate,
        ["runSpd"] = CombatStat.RunSpd,
        ["regHp"] = CombatStat.RegHp,
        ["regMp"] = CombatStat.RegMp,
        ["regCp"] = CombatStat.RegCp,
        ["weightLimit"] = CombatStat.WeightLimit,
        ["weightPenalty"] = CombatStat.WeightPenalty,
        ["mCritRate"] = CombatStat.MCritRate,
        ["mCritPower"] = CombatStat.MagicCritDmg,
        ["critDmg"] = CombatStat.CritDmg,
        ["critDmgAdd"] = CombatStat.CritDmgAdd,
        ["blowRate"] = CombatStat.BlowRate,
        ["pSkillEvas"] = CombatStat.PSkillEvasion,
        // Mobius PVP BONUS block (Stat.java:64-68): PvP damage and defence multipliers.
        ["pvpPhysDmg"] = CombatStat.PvpPhysDmg,
        ["pvpPhysSkillsDmg"] = CombatStat.PvpPhysSkillDmg,
        ["pvpPhysSkillsDef"] = CombatStat.PvpPhysSkillDef,
        ["defCritDamage"] = CombatStat.DefCritDamage,
        ["defCritRate"] = CombatStat.DefCritRate,
        ["defCritRateAdd"] = CombatStat.DefCritRateAdd,
        ["defCritDamageAdd"] = CombatStat.DefCritDamageAdd,
        // Mobius positional stats (Focus Chance 356 / Focus Power 357 / Focus Death 355 / Assassin Servitor 1348).
        ["critRatePos"] = CombatStat.CritRatePos,
        ["critDmgPos"] = CombatStat.CritDmgPos,
        ["maxHp"] = CombatStat.MaxHp,
        ["maxMp"] = CombatStat.MaxMp,
        ["maxCp"] = CombatStat.MaxCp,
        ["healEffect"] = CombatStat.HealEffect,
        ["pReuse"] = CombatStat.PReuse,
        ["mReuse"] = CombatStat.MReuse,
        ["dReuse"] = CombatStat.DReuse,
        ["sDef"] = CombatStat.SDef,
        ["rShld"] = CombatStat.RShld,
        ["reflectDam"] = CombatStat.ReflectDam,
        ["reflectSkillPhysic"] = CombatStat.ReflectSkillPhysic,
        ["reflectSkillMagic"] = CombatStat.ReflectSkillMagic,
        ["vengeancePdam"] = CombatStat.VengeancePdam,
        ["vengeanceMdam"] = CombatStat.VengeanceMdam,
        ["absorbDam"] = CombatStat.AbsorbDam,
        ["physicalMpConsumeRate"] = CombatStat.PhysicalMpConsumeRate,
        ["magicalMpConsumeRate"] = CombatStat.MagicalMpConsumeRate,
        ["danceMpConsumeRate"] = CombatStat.DanceMpConsumeRate,
        ["shieldDefAngle"] = CombatStat.ShieldDefAngle,
        ["skillCritical"] = CombatStat.SkillCritical,
        ["skillCriticalProbability"] = CombatStat.SkillCriticalProbability,
        ["atkCountMax"] = CombatStat.AtkCountMax,
        ["powerAttackAngle"] = CombatStat.PowerAttackAngle,
        ["pAtkRange"] = CombatStat.PAtkRange,
        ["breath"] = CombatStat.Breath,
        ["fall"] = CombatStat.Fall,
        ["cancelVuln"] = CombatStat.CancelVuln,
        ["debuffVuln"] = CombatStat.DebuffVuln,
        ["bleedVuln"] = CombatStat.BleedVuln,
        ["poisonVuln"] = CombatStat.PoisonVuln,
        ["stunVuln"] = CombatStat.StunVuln,
        ["paralyzeVuln"] = CombatStat.ParalyzeVuln,
        ["rootVuln"] = CombatStat.RootVuln,
        ["sleepVuln"] = CombatStat.SleepVuln,
        ["derangementVuln"] = CombatStat.DerangementVuln,
        ["holyPower"] = CombatStat.HolyPower,
        ["firePower"] = CombatStat.FirePower,
        ["waterPower"] = CombatStat.WaterPower,
        ["windPower"] = CombatStat.WindPower,
        ["earthPower"] = CombatStat.EarthPower,
        ["darkPower"] = CombatStat.DarkPower,
        ["darkRes"] = CombatStat.DarkRes,
        ["holyRes"] = CombatStat.HolyRes,
        ["fireRes"] = CombatStat.FireRes,
        ["waterRes"] = CombatStat.WaterRes,
        ["windRes"] = CombatStat.WindRes,
        ["earthRes"] = CombatStat.EarthRes,
        ["transDam"] = CombatStat.TransDam,
        ["manaShield"] = CombatStat.ManaShield,
        ["transDamToPlayer"] = CombatStat.TransDamToPlayer,
        ["cancel"] = CombatStat.Cancel,
        ["damageZoneVuln"] = CombatStat.DamageZoneVuln
    };

    static readonly Dictionary<string, SkillPosition> PositionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["front"] = SkillPosition.Front,
        ["side"] = SkillPosition.Side,
        ["behind"] = SkillPosition.Behind
    };

    readonly Dictionary<int, SkillStatEffect> _byId;
    static readonly ConcurrentDictionary<int, byte> MissingStatWarned = new();

    /// <summary>
    /// True once per skill id. The lock-free <see cref="ConcurrentDictionary{TKey,TValue}.ContainsKey"/> check comes
    /// first because <c>TryAdd</c> takes a bucket lock even when the key is already there: every stat rebuild of a
    /// player with a passive that has no stat row took that lock on the simulation thread, and the load-test profile
    /// showed attack and auto-attack ticks stalled 200-260 ms in <c>Monitor.Enter</c> under it.
    /// </summary>
    static bool FirstMissing(int skillId) =>
        !MissingStatWarned.ContainsKey(skillId) && MissingStatWarned.TryAdd(skillId, 0);

    SkillStatEffectCatalog(Dictionary<int, SkillStatEffect> byId) => _byId = byId;

    public static readonly SkillStatEffectCatalog Empty = new([]);

    public int Count => _byId.Count;

    public bool TryGet(int skillId, out SkillStatEffect effect) => _byId.TryGetValue(skillId, out effect!);

    /// <summary>
    /// Folds every source's stat funcs. Level = stored skill level, else abnormal level clamped to the skill's levels.
    /// <paramref name="onMissing"/> is invoked once per unknown skill id (fail-loud hook).
    /// <paramref name="position"/> is the owner's current attack side for Mobius positional funcs
    /// (<c>&lt;player front|behind&gt;</c>, Focus Chance / Focus Power); <see cref="SkillPosition.None"/> keeps them out.
    /// </summary>
    public CombatStatMods Collect(
        IEnumerable<SkillStatSource> sources,
        Action<int>? onMissing = null,
        SkillPosition position = SkillPosition.None,
        Func<string[], bool>? wearing = null,
        Func<string[], bool>? wearingSlot = null,
        double hpPercent = 100d)
    {
        CombatStatMods? mods = null;
        foreach (var a in sources)
        {
            if (!_byId.TryGetValue(a.SkillId, out var effect))
            {
                if (onMissing != null && FirstMissing(a.SkillId))
                    onMissing(a.SkillId);
                continue;
            }
            int level = a.SkillLevel > 0
                ? a.SkillLevel
                : (effect.Levels <= 1 ? 1 : Math.Clamp(a.AbnormalValue, 1, effect.Levels));
            mods ??= new CombatStatMods();
            foreach (var f in effect.Funcs)
            {
                if (f.Position != SkillPosition.None && f.Position != position)
                    continue;
                // Mobius skill-level <cond><using kind> (Focus Chance / Focus Power require a dagger in hand).
                if (UsingGateFails(f, wearing, wearingSlot))
                    continue;
                if (f.HpBelowPercent is int maxHpPct && hpPercent > maxHpPct)
                    continue;
                mods.Add(f, level);
            }
        }
        return mods ?? CombatStatMods.None;
    }


    static bool UsingGateFails(SkillStatFunc f, Func<string[], bool>? wearing, Func<string[], bool>? wearingSlot = null)
    {
        // No inventory context (unit tests that omit wearing) — leave kind/slot gates off.
        if (wearing == null && wearingSlot == null)
            return false;
        if (f.Using != null && (wearing == null || !wearing(f.Using)))
            return true;
        if (f.NotUsing != null && wearing != null && wearing(f.NotUsing))
            return true;
        // Fail closed when a slot gate is present but the caller gave inventory kinds without a slot checker.
        if (f.UsingSlot != null && (wearingSlot == null || !wearingSlot(f.UsingSlot)))
            return true;
        return false;
    }

    /// <summary>
    /// Folds passive skill funcs (Mobius operateType P) for the <paramref name="known"/> skill → level map into
    /// <paramref name="mods"/>. Funcs with a <c>using</c> / <c>notUsing</c> condition apply only when <paramref name="wearing"/> matches (or does not match);
    /// <c>resting</c> funcs (Vital Force) apply only when <paramref name="resting"/> says the owner is seated;
    /// <c>hpBelow</c> funcs (Final Frenzy / Final Fortress) apply only when current HP is at or below that percent.
    /// <c>moving</c> / <c>standing</c> funcs (Clear Mind) apply while the owner is moving, or standing still (not seated).
    /// </summary>
    public CombatStatMods CollectPassives(
        IReadOnlyDictionary<int, int> known,
        Func<string[], bool> wearing,
        CombatStatMods? mods = null,
        bool resting = false,
        double hpPercent = 100d,
        bool moving = false,
        bool running = false,
        bool isNight = false,
        Func<string[], bool>? wearingSlot = null,
        Action<int>? onMissing = null)
    {
        foreach (var (skillId, level) in known.OrderBy(static p => p.Key))
        {
            if (!_byId.TryGetValue(skillId, out var effect))
            {
                if (onMissing != null && FirstMissing(skillId))
                    onMissing(skillId);
                continue;
            }
            foreach (var f in effect.Funcs)
            {
                if (UsingGateFails(f, wearing, wearingSlot))
                    continue;
                if (f.Resting && !resting)
                    continue;
                if (f.Moving && !moving)
                    continue;
                if (f.Standing && (moving || resting))
                    continue;
                if (f.HpBelowPercent is int maxHpPct && hpPercent > maxHpPct)
                    continue;
                if (PassiveGateFails(f, resting, moving, running, isNight))
                    continue;
                mods ??= new CombatStatMods();
                mods.Add(f, level);
            }
        }
        return mods ?? CombatStatMods.None;
    }

    /// <summary>
    /// aCis <c>ConditionPlayerState.RUNNING</c> (vortex pin): moving and run gait.
    /// <c>ConditionGameTime</c> (Shadow Sense): <paramref name="isNight"/> must match <see cref="SkillStatFunc.Night"/> when set.
    /// </summary>
    internal static bool PassiveGateFails(
        SkillStatFunc f,
        bool resting,
        bool moving,
        bool running,
        bool isNight)
    {
        if (f.Running && !running)
            return true;
        if (f.Night is bool requiredNight && isNight != requiredNight)
            return true;
        return false;
    }

    /// <summary>
    /// Folds only the functions gated on an attack side (<c>&lt;player front|behind&gt;</c>). Mobius resolves those in
    /// <c>calcStat(stat, …, target, skill)</c>, so they must not sit on the cached player stat line — they are folded per
    /// swing. Returns <see cref="CombatStatMods.None"/> when no active abnormal has positional funcs.
    /// </summary>
    public CombatStatMods CollectPositional(
        IEnumerable<SkillStatSource> sources,
        SkillPosition position,
        Func<string[], bool>? wearing = null,
        Func<string[], bool>? wearingSlot = null)
    {
        if (position == SkillPosition.None)
            return CombatStatMods.None;
        CombatStatMods? mods = null;
        foreach (var a in sources)
        {
            if (!_byId.TryGetValue(a.SkillId, out var effect))
                continue;
            int level = a.SkillLevel > 0
                ? a.SkillLevel
                : (effect.Levels <= 1 ? 1 : Math.Clamp(a.AbnormalValue, 1, effect.Levels));
            foreach (var f in effect.Funcs)
            {
                if (f.Position == SkillPosition.None || f.Position != position)
                    continue;
                if (UsingGateFails(f, wearing, wearingSlot))
                    continue;
                mods ??= new CombatStatMods();
                mods.Add(f, level);
            }
        }
        return mods ?? CombatStatMods.None;
    }

    /// <summary>
    /// aCis <c>calcStat</c> runs funcs in pipeline order; a later <c>FuncSet</c> overwrites the running value while
    /// <c>FuncAdd</c> accumulates. Used for <see cref="CombatStat.AtkCountMax"/> so Focus Attack (317) SET after Mastery/Fell Swoop ADDs.
    /// Passives fold before abnormal buff funcs; each skill keeps XML effect order.
    /// </summary>
    public static int FoldOrderedStat(
        CombatStat stat,
        SkillStatEffectCatalog passives,
        SkillStatEffectCatalog actives,
        IReadOnlyDictionary<int, int> passiveLevels,
        IEnumerable<SkillStatSource> abnormalSources,
        Func<string[], bool> wearing,
        double init,
        bool resting = false,
        double hpPercent = 100d,
        bool moving = false,
        bool running = false,
        bool isNight = false,
        Func<string[], bool>? wearingSlot = null,
        IEnumerable<SkillStatFunc>? extraFuncs = null)
    {
        double value = init;
        void ApplyFuncs(SkillStatEffect effect, int level)
        {
            var hits = new List<(int XmlIndex, SkillStatFunc Func)>();
            for (int fi = 0; fi < effect.Funcs.Count; fi++)
            {
                var f = effect.Funcs[fi];
                if (f.Stat != stat)
                    continue;
                if (UsingGateFails(f, wearing, wearingSlot))
                    continue;
                if (f.Resting && !resting)
                    continue;
                if (f.Moving && !moving)
                    continue;
                if (f.Standing && (moving || resting))
                    continue;
                if (f.HpBelowPercent is int maxHpPct && hpPercent > maxHpPct)
                    continue;
                if (PassiveGateFails(f, resting, moving, running, isNight))
                    continue;
                hits.Add((fi, f));
            }
            foreach (var (_, f) in hits.OrderBy(h => h.Func.Order).ThenBy(h => h.XmlIndex))
            {
                double v = f.ValueAt(level);
                value = f.Op switch
                {
                    '=' => v,
                    'a' => value + v,
                    's' => value - v,
                    'm' => value * v,
                    'b' => value + init * v,
                    'p' => value * (1d - v / 100d),
                    _ => value
                };
            }
        }

        foreach (var (skillId, level) in passiveLevels.OrderBy(static p => p.Key))
        {
            if (passives.TryGet(skillId, out var passive))
                ApplyFuncs(passive, level);
        }

        foreach (var a in abnormalSources)
        {
            if (!actives.TryGet(a.SkillId, out var active))
                continue;
            int level = a.SkillLevel > 0
                ? a.SkillLevel
                : (active.Levels <= 1 ? 1 : Math.Clamp(a.AbnormalValue, 1, active.Levels));
            ApplyFuncs(active, level);
        }

        if (extraFuncs != null)
        {
            foreach (var f in extraFuncs)
            {
                if (f.Stat != stat)
                    continue;
                double v = f.ValueAt(1);
                value = f.Op switch
                {
                    '=' => v,
                    'a' => value + v,
                    's' => value - v,
                    'm' => value * v,
                    'b' => value + init * v,
                    'p' => value * (1d - v / 100d),
                    _ => value
                };
            }
        }

        return (int)Math.Max(0, Math.Floor(value));
    }

    public static SkillStatEffectCatalog LoadPassives() => LoadFile(PassivesFileName);

    public static SkillStatEffectCatalog LoadDefault() => LoadFile(FileName);

    static SkillStatEffectCatalog LoadFile(string fileName)
    {
        var path = TeleportCatalog.FindFile(fileName);
        return path == null ? Empty : Parse(File.ReadAllText(path), path);
    }

    public static SkillStatEffectCatalog Parse(string json, string source = FileName)
    {
        bool strictPassives = source.Contains(PassivesFileName, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(json);
        var byId = new Dictionary<int, SkillStatEffect>();
        if (!doc.RootElement.TryGetProperty("skills", out var skills))
            throw new InvalidDataException($"{source} has no skills.");
        foreach (var row in skills.EnumerateArray())
        {
            int id = row.GetProperty("skillId").GetInt32();
            int levels = row.TryGetProperty("levels", out var lv) ? lv.GetInt32() : 1;
            string name = row.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var funcs = new List<SkillStatFunc>();
            foreach (var e in row.GetProperty("effects").EnumerateArray())
            {
                string statKey = e.GetProperty("stat").GetString() ?? "";
                if (!StatNames.TryGetValue(statKey, out var stat))
                {
                    if (strictPassives)
                        throw new InvalidDataException($"{source} skillId={id} unknown stat '{statKey}'");
                    continue;
                }
                char op = (e.GetProperty("op").GetString() ?? "") switch
                {
                    "mul" => 'm',
                    "add" => 'a',
                    "sub" => 's',
                    "set" => '=',
                    "subDiv" => 'v',
                    "basemul" => 'b',
                    "addMul" => 'p',
                    _ => '?'
                };
                if (op == '?')
                {
                    if (strictPassives)
                        throw new InvalidDataException($"{source} skillId={id} unknown op");
                    continue;
                }
                var values = e.GetProperty("values").EnumerateArray().Select(v => v.GetDouble()).ToArray();
                string[]? usingKinds = e.TryGetProperty("using", out var u)
                    ? u.EnumerateArray().Select(k => (k.GetString() ?? "").ToUpperInvariant()).ToArray()
                    : null;
                bool resting = e.TryGetProperty("resting", out var r) && r.GetBoolean();
                SkillPosition position = e.TryGetProperty("position", out var p) &&
                    PositionNames.TryGetValue(p.GetString() ?? "", out var parsedPosition)
                        ? parsedPosition
                        : SkillPosition.None;
                int? hpBelow = e.TryGetProperty("hpBelow", out var hp) ? hp.GetInt32() : null;
                bool moving = e.TryGetProperty("moving", out var mv) && mv.GetBoolean();
                bool standing = e.TryGetProperty("standing", out var st) && st.GetBoolean();
                string[]? notUsing = e.TryGetProperty("notUsing", out var nu)
                    ? nu.EnumerateArray().Select(k => (k.GetString() ?? "").ToUpperInvariant()).ToArray()
                    : null;
                string[]? usingSlot = e.TryGetProperty("usingSlot", out var us)
                    ? us.EnumerateArray().Select(k => (k.GetString() ?? "").ToLowerInvariant()).ToArray()
                    : null;
                bool runningGate = e.TryGetProperty("running", out var rg) && rg.GetBoolean();
                bool? nightGate = e.TryGetProperty("night", out var ng) ? ng.GetBoolean() : null;
                int order = e.TryGetProperty("order", out var ord) ? ord.GetInt32() : 0;
                funcs.Add(new SkillStatFunc(stat, op, values, usingKinds, resting, position, hpBelow, moving, standing, notUsing, usingSlot, runningGate, nightGate, order));
            }
            // A passive row with no effects is a real passive that grants no combat stat mod (Lucky 194,
            // Expertise D 239, Create Item 172, Divine Inspiration 1405, Equip Set Items 3006). Keep it in the
            // catalog so a learned passive always resolves; an empty func list means "adds nothing".
            string[]? skillUsing = row.TryGetProperty("using", out var su)
                ? su.EnumerateArray().Select(k => (k.GetString() ?? "").ToUpperInvariant()).ToArray()
                : null;
            byId[id] = new SkillStatEffect(id, name, Math.Max(1, levels), funcs) { Using = skillUsing };
        }
        return new SkillStatEffectCatalog(byId);
    }
}

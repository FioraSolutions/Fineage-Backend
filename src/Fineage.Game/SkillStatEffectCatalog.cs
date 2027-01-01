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

    static readonly Dictionary<string, StatSlot> BaseStatNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["str"] = StatSlot.Str,
        ["dex"] = StatSlot.Dex,
        ["con"] = StatSlot.Con,
        ["int"] = StatSlot.Int,
        ["wit"] = StatSlot.Wit,
        ["men"] = StatSlot.Men,
    };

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
        // maxLoad maps to MAX_LOAD (carry cap) on aCis — both mul and add fold on WeightLimit.
        ["weightPenalty"] = CombatStat.WeightPenalty,
        ["mCritRate"] = CombatStat.MCritRate,
        ["mCritPower"] = CombatStat.MagicCritDmg,
        ["critDmg"] = CombatStat.CritDmg,
        ["critDmgAdd"] = CombatStat.CritDmgAdd,
        ["critVuln"] = CombatStat.CritVuln,
        ["blowRate"] = CombatStat.BlowRate,
        ["lethalRate"] = CombatStat.LethalRate,
        ["pSkillEvas"] = CombatStat.PSkillEvasion,
        // Mobius PVP BONUS block (Stat.java:64-68): PvP damage and defence multipliers.
        ["pvpPhysDmg"] = CombatStat.PvpPhysDmg,
        ["pvpPhysSkillsDmg"] = CombatStat.PvpPhysSkillDmg,
        ["pvpMagicalDmg"] = CombatStat.PvpMagicalDmg,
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
        ["skillMastery"] = CombatStat.SkillMastery,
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
        ["damageZoneVuln"] = CombatStat.DamageZoneVuln,
        ["bowWpnVuln"] = CombatStat.BowWpnVuln,
        ["bluntWpnVuln"] = CombatStat.BluntWpnVuln,
        ["daggerWpnVuln"] = CombatStat.DaggerWpnVuln,
        ["swordWpnVuln"] = CombatStat.SwordWpnVuln,
        ["dualWpnVuln"] = CombatStat.DualWpnVuln,
        ["dualFistWpnVuln"] = CombatStat.DualFistWpnVuln,
        ["poleWpnVuln"] = CombatStat.PoleWpnVuln,
        ["bigSwordWpnVuln"] = CombatStat.BigSwordWpnVuln,
        ["bigBluntWpnVuln"] = CombatStat.BigBluntWpnVuln,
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
    public CombatStatMods? Collect(
        IEnumerable<SkillStatSource> sources,
        Action<int>? onMissing = null,
        SkillPosition position = SkillPosition.None,
        Func<string[], bool>? wearing = null,
        Func<string[], bool>? wearingSlot = null,
        double hpPercent = 100d,
        CombatStatMods? mods = null)
    {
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
            mods = EnsureMutable(mods);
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
        return mods;
    }

    static CombatStatMods EnsureMutable(CombatStatMods? mods) =>
        mods is null || ReferenceEquals(mods, CombatStatMods.None) ? new CombatStatMods() : mods;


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
    public CombatStatMods? CollectPassives(
        IReadOnlyDictionary<int, int> known,
        Func<string[], bool> wearing,
        CombatStatMods? mods = null,
        bool resting = false,
        double hpPercent = 100d,
        bool moving = false,
        bool running = false,
        bool isNight = false,
        Func<string[], bool>? wearingSlot = null,
        Action<int>? onMissing = null,
        SkillPosition position = SkillPosition.None)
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
                if (f.Position != SkillPosition.None && f.Position != position)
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
                if (PassiveGateFails(f, running, isNight))
                    continue;
                mods = EnsureMutable(mods);
                mods.Add(f, level);
            }
        }
        return mods;
    }

    /// <summary>Folds passive base-stat funcs (armor sets) into <paramref name="mods"/>.</summary>
    public PlayerBaseStatMods CollectBaseStatPassives(
        IReadOnlyDictionary<int, int> known,
        Func<string[], bool> wearing,
        PlayerBaseStatMods? mods = null,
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
            if (effect.BaseStatFuncs.Count == 0)
                continue;
            foreach (var f in effect.BaseStatFuncs)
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
                if (PassiveBaseGateFails(f, running, isNight))
                    continue;
                mods = EnsureBaseMutable(mods);
                mods.Add(f, level);
            }
        }

        return mods ?? PlayerBaseStatMods.None;
    }

    static PlayerBaseStatMods EnsureBaseMutable(PlayerBaseStatMods? mods) =>
        mods is null || ReferenceEquals(mods, PlayerBaseStatMods.None) ? new PlayerBaseStatMods() : mods;

    static NpcRaceStatFunc ParseNpcRaceFunc(int id, JsonElement e, string source, bool strictPassives)
    {
        string statKey = e.GetProperty("stat").GetString() ?? "";
        if (!NpcRaceStatCatalog.TryParseStatKey(statKey, out var attack, out var category))
            throw new InvalidDataException($"{source} skillId={id} not an NPC race stat '{statKey}'");
        char op = (e.GetProperty("op").GetString() ?? "") switch
        {
            "mul" => 'm',
            "add" => 'a',
            "sub" => 's',
            "set" => '=',
            _ => '?'
        };
        if (op == '?')
            throw new InvalidDataException($"{source} skillId={id} unknown NPC race op");
        var values = e.GetProperty("values").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        string[]? usingKinds = e.TryGetProperty("using", out var u)
            ? u.EnumerateArray().Select(k => (k.GetString() ?? "").ToUpperInvariant()).ToArray()
            : null;
        bool resting = e.TryGetProperty("resting", out var r) && r.GetBoolean();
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
        int order = e.TryGetProperty("order", out var ord)
            ? ord.GetInt32()
            : strictPassives
                ? throw new InvalidDataException($"{source} skillId={id} NPC race stat={statKey} missing order")
                : SkillStatOrderCatalog.DefaultOrderForOp(op);
        return new NpcRaceStatFunc(attack, category, op, values, usingKinds, resting, hpBelow, moving, standing,
            notUsing, usingSlot, runningGate, nightGate, order);
    }

    public NpcRaceStatMods? CollectNpcRace(
        IEnumerable<SkillStatSource> sources,
        Func<string[], bool>? wearing = null,
        Func<string[], bool>? wearingSlot = null,
        double hpPercent = 100d,
        NpcRaceStatMods? mods = null)
    {
        foreach (var a in sources)
        {
            if (!_byId.TryGetValue(a.SkillId, out var effect) || effect.NpcRaceFuncs.Count == 0)
                continue;
            int level = a.SkillLevel > 0
                ? a.SkillLevel
                : (effect.Levels <= 1 ? 1 : Math.Clamp(a.AbnormalValue, 1, effect.Levels));
            mods = EnsureNpcRaceMutable(mods);
            foreach (var f in effect.NpcRaceFuncs)
            {
                if (NpcRaceGateFails(f, wearing, wearingSlot, hpPercent))
                    continue;
                mods.Add(f, level);
            }
        }

        return mods;
    }

    public NpcRaceStatMods? CollectNpcRacePassives(
        IReadOnlyDictionary<int, int> known,
        Func<string[], bool> wearing,
        NpcRaceStatMods? mods = null,
        bool resting = false,
        double hpPercent = 100d,
        bool moving = false,
        bool running = false,
        bool isNight = false,
        Func<string[], bool>? wearingSlot = null)
    {
        foreach (var (skillId, level) in known.OrderBy(static p => p.Key))
        {
            if (!_byId.TryGetValue(skillId, out var effect) || effect.NpcRaceFuncs.Count == 0)
                continue;
            mods = EnsureNpcRaceMutable(mods);
            foreach (var f in effect.NpcRaceFuncs)
            {
                if (NpcRaceGateFails(f, wearing, wearingSlot, hpPercent, resting, moving, running, isNight))
                    continue;
                mods.Add(f, level);
            }
        }

        return mods;
    }

    static NpcRaceStatMods EnsureNpcRaceMutable(NpcRaceStatMods? mods) =>
        mods is null || ReferenceEquals(mods, NpcRaceStatMods.None) ? new NpcRaceStatMods() : mods;

    static bool NpcRaceGateFails(
        NpcRaceStatFunc f,
        Func<string[], bool>? wearing,
        Func<string[], bool>? wearingSlot,
        double hpPercent,
        bool resting = false,
        bool moving = false,
        bool running = false,
        bool isNight = false)
    {
        if (NpcRaceUsingGateFails(f, wearing, wearingSlot))
            return true;
        if (f.Resting && !resting)
            return true;
        if (f.Moving && !moving)
            return true;
        if (f.Standing && moving)
            return true;
        if (f.HpBelowPercent is int maxHpPct && hpPercent > maxHpPct)
            return true;
        if (f.Running && !running)
            return true;
        if (f.Night is bool requiredNight && isNight != requiredNight)
            return true;
        return false;
    }

    static bool NpcRaceUsingGateFails(
        NpcRaceStatFunc f,
        Func<string[], bool>? wearing,
        Func<string[], bool>? wearingSlot)
    {
        if (wearing == null && wearingSlot == null)
            return false;
        if (f.Using != null && (wearing == null || !wearing(f.Using)))
            return true;
        if (f.NotUsing != null && wearing != null && wearing(f.NotUsing))
            return true;
        if (f.UsingSlot != null && (wearingSlot == null || !wearingSlot(f.UsingSlot)))
            return true;
        return false;
    }

    static bool UsingGateFails(BaseStatFunc f, Func<string[], bool>? wearing, Func<string[], bool>? wearingSlot)
    {
        if (wearing == null && wearingSlot == null)
            return false;
        if (f.Using != null && (wearing == null || !wearing(f.Using)))
            return true;
        if (f.NotUsing != null && wearing != null && wearing(f.NotUsing))
            return true;
        if (f.UsingSlot != null && (wearingSlot == null || !wearingSlot(f.UsingSlot)))
            return true;
        return false;
    }

    static bool PassiveBaseGateFails(BaseStatFunc f, bool running, bool isNight)
    {
        if (f.Running && !running)
            return true;
        if (f.Night is bool requiredNight && isNight != requiredNight)
            return true;
        return false;
    }

    /// <summary>
    /// aCis <c>ConditionPlayerState.RUNNING</c> (vortex pin): moving and run gait.
    /// <c>ConditionGameTime</c> (Shadow Sense): <paramref name="isNight"/> must match <see cref="SkillStatFunc.Night"/> when set.
    /// </summary>
    internal static bool PassiveGateFails(SkillStatFunc f, bool running, bool isNight)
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
    public CombatStatMods? CollectPositional(
        IEnumerable<SkillStatSource> sources,
        SkillPosition position,
        Func<string[], bool>? wearing = null,
        Func<string[], bool>? wearingSlot = null,
        CombatStatMods? mods = null)
    {
        if (position == SkillPosition.None)
            return mods;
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
                mods = EnsureMutable(mods);
                mods.Add(f, level);
            }
        }
        return mods;
    }

    /// <summary>Passive weapon SA / set rows with <c>&lt;player front|behind&gt;</c> (not folded on the cached stat line).</summary>
    public CombatStatMods? CollectPositionalPassives(
        IReadOnlyDictionary<int, int> known,
        SkillPosition position,
        Func<string[], bool> wearing,
        CombatStatMods? mods = null,
        bool running = false,
        bool isNight = false,
        Func<string[], bool>? wearingSlot = null)
    {
        if (position == SkillPosition.None)
            return mods;
        foreach (var (skillId, level) in known.OrderBy(static p => p.Key))
        {
            if (!_byId.TryGetValue(skillId, out var effect))
                continue;
            foreach (var f in effect.Funcs)
            {
                if (f.Position == SkillPosition.None || f.Position != position)
                    continue;
                if (UsingGateFails(f, wearing, wearingSlot))
                    continue;
                if (PassiveGateFails(f, running, isNight))
                    continue;
                mods = EnsureMutable(mods);
                mods.Add(f, level);
            }
        }
        return mods;
    }

    /// <summary>Resolve a catalog stat key to <see cref="CombatStat"/> (for folded NPC weapon vuln rows).</summary>
    public static bool TryCombatStatKey(string statKey, out CombatStat stat) =>
        StatNames.TryGetValue(statKey, out stat);

    public static SkillStatEffectCatalog LoadPassives() => LoadFile(PassivesFileName, strictPassives: true);

    public static SkillStatEffectCatalog LoadDefault() => LoadFile(FileName, strictPassives: false);

    static SkillStatEffectCatalog LoadFile(string fileName, bool strictPassives)
    {
        var path = TeleportCatalog.FindFile(fileName);
        return path == null ? Empty : Parse(File.ReadAllText(path), path, strictPassives);
    }

    public static SkillStatEffectCatalog Parse(string json, string source = FileName, bool strictPassives = false)
    {
        using var doc = JsonDocument.Parse(json);
        var byId = new Dictionary<int, SkillStatEffect>();
        if (!doc.RootElement.TryGetProperty("skills", out var skills))
            throw new InvalidDataException($"{source} has no skills.");
        foreach (var row in skills.EnumerateArray())
        {
            int id = row.GetProperty("skillId").GetInt32();
            int levels = row.TryGetProperty("levels", out var lv) ? lv.GetInt32() : 1;
            string name = row.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            string[]? skillUsing = row.TryGetProperty("using", out var su)
                ? su.EnumerateArray().Select(k => (k.GetString() ?? "").ToUpperInvariant()).ToArray()
                : null;
            skillUsing = WeaponUsingKindsForStatFuncs(skillUsing);
            var funcs = new List<SkillStatFunc>();
            var baseFuncs = new List<BaseStatFunc>();
            var npcRaceFuncs = new List<NpcRaceStatFunc>();
            if (row.TryGetProperty("baseStatEffects", out var baseArr))
            {
                foreach (var e in baseArr.EnumerateArray())
                    baseFuncs.Add(ParseBaseStatFunc(id, e, source, strictPassives));
            }
            foreach (var e in row.TryGetProperty("effects", out var eff)
                         ? eff.EnumerateArray()
                         : Enumerable.Empty<JsonElement>())
            {
                string statKey = e.GetProperty("stat").GetString() ?? "";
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

                if (NpcRaceStatCatalog.IsNpcRaceStatKey(statKey))
                {
                    npcRaceFuncs.Add(ParseNpcRaceFunc(id, e, source, strictPassives));
                    continue;
                }

                CombatStat stat;
                if (statKey == "maxLoad")
                {
                    stat = CombatStat.WeightLimit;
                }
                else if (!StatNames.TryGetValue(statKey, out stat))
                {
                    if (strictPassives)
                        throw new InvalidDataException($"{source} skillId={id} unknown stat '{statKey}'");
                    continue;
                }

                var values = e.GetProperty("values").EnumerateArray().Select(v => v.GetDouble()).ToArray();
                string[]? usingKinds = WeaponUsingKindsForStatFuncs(
                    e.TryGetProperty("using", out var u)
                        ? u.EnumerateArray().Select(k => (k.GetString() ?? "").ToUpperInvariant()).ToArray()
                        : skillUsing);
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
                int order = e.TryGetProperty("order", out var ord)
                    ? ord.GetInt32()
                    : strictPassives && SkillStatOrderCatalog.NeedsOrderedFold(stat)
                        ? throw new InvalidDataException($"{source} skillId={id} effect stat={statKey} missing order")
                        : SkillStatOrderCatalog.DefaultOrderForOp(op);
                funcs.Add(new SkillStatFunc(stat, op, values, usingKinds, resting, position, hpBelow, moving, standing, notUsing, usingSlot, runningGate, nightGate, order));
            }
            // A passive row with no effects is a real passive that grants no combat stat mod (Lucky 194,
            // Expertise D 239, Create Item 172, Divine Inspiration 1405, Equip Set Items 3006). Keep it in the
            // catalog so a learned passive always resolves; an empty func list means "adds nothing".
            byId[id] = new SkillStatEffect(id, name, Math.Max(1, levels), funcs)
            {
                Using = skillUsing,
                BaseStatFuncs = baseFuncs,
                NpcRaceFuncs = npcRaceFuncs,
            };
        }
        return new SkillStatEffectCatalog(byId);
    }

    /// <summary>
    /// Mobius cast cond uses <c>DAGGER,DUALDAGGER</c> for dagger buffs; aCis <c>weaponsAllowed</c> lists DAGGER only.
    /// Stat func folds use the same gate as the skill cast.
    /// </summary>
    static string[]? WeaponUsingKindsForStatFuncs(string[]? kinds)
    {
        if (kinds is not { Length: > 0 })
            return kinds;
        bool hasDagger = false;
        bool hasDual = false;
        foreach (string k in kinds)
        {
            if (k.Equals("DAGGER", StringComparison.OrdinalIgnoreCase))
                hasDagger = true;
            else if (k.Equals("DUALDAGGER", StringComparison.OrdinalIgnoreCase))
                hasDual = true;
        }

        if (hasDagger && !hasDual)
        {
            var expanded = new string[kinds.Length + 1];
            kinds.CopyTo(expanded, 0);
            expanded[^1] = "DUALDAGGER";
            return expanded;
        }

        return kinds;
    }

    static BaseStatFunc ParseBaseStatFunc(int id, JsonElement e, string source, bool strictPassives)
    {
        string statKey = e.GetProperty("stat").GetString() ?? "";
        if (!BaseStatNames.TryGetValue(statKey, out var slot))
        {
            if (strictPassives)
                throw new InvalidDataException($"{source} skillId={id} unknown base stat '{statKey}'");
            throw new InvalidDataException($"{source} skillId={id} unknown base stat '{statKey}'");
        }
        char op = (e.GetProperty("op").GetString() ?? "") switch
        {
            "mul" => 'm',
            "add" => 'a',
            "sub" => 's',
            "set" => '=',
            _ => '?'
        };
        if (op == '?')
            throw new InvalidDataException($"{source} skillId={id} unknown base-stat op");
        var values = e.GetProperty("values").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        string[]? usingKinds = e.TryGetProperty("using", out var u)
            ? u.EnumerateArray().Select(k => (k.GetString() ?? "").ToUpperInvariant()).ToArray()
            : null;
        bool resting = e.TryGetProperty("resting", out var r) && r.GetBoolean();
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
        int order = e.TryGetProperty("order", out var ord)
            ? ord.GetInt32()
            : strictPassives
                ? throw new InvalidDataException($"{source} skillId={id} base stat={statKey} missing order")
                : 64;
        return new BaseStatFunc(slot, op, values, usingKinds, resting, hpBelow, moving, standing, notUsing, usingSlot,
            runningGate, nightGate, order);
    }
}

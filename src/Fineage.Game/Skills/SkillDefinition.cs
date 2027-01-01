namespace Fineage.Game.Skills;

/// <summary>One Interlude skill template (all levels).</summary>
public sealed class SkillDefinition
{
    readonly SkillLevelData[] _levels;

    public SkillDefinition(
        int skillId,
        string name,
        bool passive,
        string operateType,
        string targetType,
        int castRange,
        int reuseDelayMs,
        int abnormalTimeSeconds,
        bool isDebuff,
        SkillLevelData[] levels)
    {
        SkillId = skillId;
        Name = name;
        Passive = passive;
        OperateType = operateType;
        TargetType = targetType;
        CastRange = castRange;
        ReuseDelayMs = reuseDelayMs;
        AbnormalTimeSeconds = Math.Max(0, abnormalTimeSeconds);
        IsDebuff = isDebuff;
        _levels = levels;
    }

    public int SkillId { get; }

    /// <summary>Mobius isMagic: 0 physical, 1 magic, 2 static.</summary>
    public int MagicType { get; init; }

    /// <summary>aCis <c>staticHitTime</c>: catalog hit/cool without cast-speed or shot-speed changes.</summary>
    public bool StaticHitTime { get; init; }

    /// <summary>
    /// aCis <c>staticReuse</c>: catalog reuse at cast begin; spirit shot stays charged after effect
    /// (<c>setChargedShot(..., isStaticReuse())</c>).
    /// </summary>
    public bool StaticReuse { get; init; }

    /// <summary>Mobius effectRange (escape range at launch); 0 = use <see cref="CastRange"/>.</summary>
    public int EffectRange { get; init; }

    /// <summary>Mobius <c>affectRange</c> when the datapack uses one radius for every rank.</summary>
    public int AffectRange { get; init; }

    /// <summary>Per-rank <c>affectRange</c> table when Mobius uses <c>#affectRange</c> (e.g. Provoke 500/700/900).</summary>
    public int[] AffectRangeLevels { get; init; } = [];

    /// <summary>Mobius <c>affectRange</c> at <paramref name="skillLevel"/>; 0 when unset (caller applies the family default).</summary>
    public int AffectRangeAt(int skillLevel)
    {
        if (AffectRangeLevels.Length > 0)
        {
            int index = Math.Clamp(Math.Max(1, skillLevel), 1, AffectRangeLevels.Length) - 1;
            return Math.Max(0, AffectRangeLevels[index]);
        }
        return Math.Max(0, AffectRange);
    }

    public string Name { get; }

    public bool Passive { get; }

    public string OperateType { get; }

    public string TargetType { get; }

    public int CastRange { get; }

    public int ReuseDelayMs { get; }

    /// <summary>Template reuse, or the per-level table when this rank lists its own delay.</summary>
    public int ReuseDelayMsAt(int level) =>
        TryLevelData(level, out var data) && data.ReuseDelayMs is int ms ? Math.Max(0, ms) : ReuseDelayMs;


    /// <summary>
    /// Mobius <c>coolTime</c> at <paramref name="level"/> (the aftercast; with <see cref="HitTimeMs"/> it is <c>skillTime</c>,
    /// Creature.java:1809). A missing rank or a rank without a value is an error naming the skill, level and file, never 0.
    /// </summary>
    public int HitTimeMsAt(int level)
    {
        if (!TryLevelData(level, out var data))
            throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill, SkillId,
                $"skill {SkillId} '{Name}' has no level {level} (it has {_levels.Length}), so hitTimeMs is unknown in {SkillCatalog.FileName}");
        return data.HitTimeMs ?? throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill, SkillId,
            $"skill {SkillId} '{Name}' level {level} has no hitTimeMs in {SkillCatalog.FileName}");
    }

    /// <summary>
    /// Mobius <c>coolTime</c> at <paramref name="level"/> (the aftercast; with <see cref="HitTimeMsAt"/> it is <c>skillTime</c>,
    /// Creature.java:1809). A missing rank or a rank without a value is an error naming the skill, level and file, never 0.
    /// </summary>
    public int CoolTimeMsAt(int level)
    {
        if (!TryLevelData(level, out var data))
            throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill, SkillId,
                $"skill {SkillId} '{Name}' has no level {level} (it has {_levels.Length}), so coolTimeMs is unknown in {SkillCatalog.FileName}");
        return data.CoolTimeMs ?? throw Fineage.Game.RequiredData.Required.Missing(Fineage.Game.RequiredData.RequiredDataKind.Skill, SkillId,
            $"skill {SkillId} '{Name}' level {level} has no coolTimeMs in {SkillCatalog.FileName}");
    }

    /// <summary>Mobius <c>abnormalTime</c> in seconds. 0 when the skill does not apply an abnormal.</summary>
    public int AbnormalTimeSeconds { get; }

    public bool IsDebuff { get; }

    /// <summary>Mobius <c>canBeDispeled</c> (datapack default true). Cleanse / Cancellation skip when false.</summary>
    public bool CanBeDispeled { get; init; } = true;

    /// <summary>Mobius <c>abnormalType</c> slot (POISON, TURN_FLEE, BLEEDING, …). Empty when unset.</summary>
    public string AbnormalType { get; init; } = "";

    /// <summary>Mobius <c>abnormalVisualEffect</c> (STEALTH, DOT_POISON, FLESH_STONE, …). Empty when unset.</summary>
    public string AbnormalVisualEffect { get; init; } = "";

    /// <summary>Mobius <c>trait</c> (POISON, HOLD, DERANGEMENT, …). Empty when unset.</summary>
    public string Trait { get; init; } = "";

    /// <summary>
    /// Mobius <c>activateRate</c> for <c>calcSkillSuccess</c>.
    /// −1 = always land (no roll); per-level table uses <see cref="ActivateRateLevels"/>.
    /// </summary>
    public int ActivateRate { get; init; }

    /// <summary>Per-rank <c>activateRate</c> when Mobius uses a level table (e.g. Curse of Shade 4705).</summary>
    public int[] ActivateRateLevels { get; init; } = [];

    /// <summary>Mobius <c>activateRate</c> at <paramref name="skillLevel"/>.</summary>
    public int ActivateRateAt(int skillLevel)
    {
        if (DebuffLandMetadata.IsGuaranteedLand(ActivateRate))
            return ActivateRate;
        if (ActivateRateLevels.Length > 0)
        {
            int index = Math.Clamp(Math.Max(1, skillLevel), 1, ActivateRateLevels.Length) - 1;
            return ActivateRateLevels[index];
        }
        return ActivateRate;
    }

    /// <summary>Mobius <c>lvlBonusRate</c> in calcSkillSuccess (default 1).</summary>
    public int LvlBonusRate { get; init; } = 1;

    /// <summary>Mobius <c>basicProperty</c> (CON, MEN, …). Empty = none → always land.</summary>
    public string BasicProperty { get; init; } = "";

    /// <summary>aCis <c>lvlDepend</c> for <c>Formulas.getLevelModifier</c> (PR B2). Null when not imported.</summary>
    public int? LevelDepend { get; init; }

    /// <summary>True when <see cref="LevelDepend"/> was imported (including explicit <c>0</c>).</summary>
    public bool LevelDependImported => LevelDepend.HasValue;

    /// <summary>aCis <c>ignoreResists</c> on <c>L2Skill</c> (PR B2).</summary>
    public bool IgnoreResists { get; init; }

    /// <summary>aCis 382 datapack <c>skillType</c> (PDAM, MDAM, BUFF, …).</summary>
    public string AcisSkillType { get; init; } = "";

    /// <summary>aCis <c>maxNegated</c> (-1 = unlimited). Default 5 when unset in datapack.</summary>
    public int MaxNegatedEffects { get; init; } = 5;

    /// <summary>aCis <c>L2SkillType.DRAIN</c> — restore uses <see cref="SkillLevelData.AbsorbPart"/> / <see cref="SkillLevelData.AbsorbAbs"/>.</summary>
    public bool IsAcisDrain =>
        string.Equals(AcisSkillType, "DRAIN", StringComparison.OrdinalIgnoreCase);

    /// <summary>aCis <c>L2SkillType.MANADAM</c> — instant MP hit uses <c>Formulas.calcManaDam</c>.</summary>
    public bool IsAcisManaDam =>
        string.Equals(AcisSkillType, "MANADAM", StringComparison.OrdinalIgnoreCase);

    /// <summary>aCis <c>canBeReflected</c> (hero debuffs false; default true).</summary>
    public bool CanBeReflected { get; init; } = true;

    /// <summary>aCis <c>castRange</c> for <c>calcSkillReflect</c> (-1 when omitted in datapack).</summary>
    public int AcisCastRange { get; init; } = -1;

    /// <summary>aCis <c>L2Skill.getElement()</c> name (FIRE, WATER, WIND, …). Empty when non-elemental.</summary>
    public string Element { get; init; } = "";

    /// <summary>Resolved aCis <c>getEffectType()</c> (PR B2 land-rate stat/vuln switch).</summary>
    public string EffectType { get; init; } = "";

    /// <summary>Resolved aCis <c>getEffectPower()</c> when uniform across ranks; else use <see cref="EffectPowerLevels"/>.</summary>
    public int EffectPower { get; init; }

    /// <summary>Per-rank resolved aCis <c>getEffectPower()</c> when it varies by level.</summary>
    public int[] EffectPowerLevels { get; init; } = [];

    /// <summary>aCis <c>getEffectPower()</c> at <paramref name="skillLevel"/>; 0 when not imported.</summary>
    public int EffectPowerAt(int skillLevel)
    {
        if (EffectPowerLevels.Length > 0)
        {
            int index = Math.Clamp(Math.Max(1, skillLevel), 1, EffectPowerLevels.Length) - 1;
            return EffectPowerLevels[index];
        }
        return EffectPower;
    }

    /// <summary>Lossless aCis effect templates for per-effect <c>calcEffectSuccess</c> (PR B2).</summary>
    public IReadOnlyList<AcisLandEffectTemplate> LandEffectTemplates { get; init; } = [];

    /// <summary>
    /// Mobius <c>effectPoint</c> hate the hit itself writes on an attackable victim, per skill level (a scalar row is
    /// repeated). <c>onMagicHitTimer</c> runs <c>addDamageHate(this, 0, −effectPoint)</c> when it is negative and
    /// <c>reduceHate(this, effectPoint)</c> when positive, before the skill's <c>&lt;for&gt;</c> payloads. Empty = flat 0.
    /// </summary>
    public IReadOnlyList<int> EffectPoints { get; init; } = [];

    /// <summary>The cast-level entry of <see cref="EffectPoints"/> (0 when the row has none).</summary>
    public int EffectPointAt(int skillLevel)
    {
        if (EffectPoints.Count == 0)
            return 0;
        int index = Math.Clamp(Math.Max(1, skillLevel), 1, EffectPoints.Count) - 1;
        return EffectPoints[index];
    }

    /// <summary>
    /// Mobius <c>&lt;cond msgId="113"&gt;&lt;using kind="DAGGER,DUALDAGGER"/&gt;&lt;/cond&gt;</c>: the weapon kinds the
    /// cast needs. Empty = no gate. Applies to every skill Mobius parses the condition for, derangement utilities
    /// (Bluff 358) included — not only damage nukes.
    /// </summary>
    public string[] UsingKinds { get; init; } = [];

    /// <summary>aCis <c>&lt;cond&gt;</c> blocks in XML order (shared <see cref="SkillCastConditionEvaluator"/>).</summary>
    public IReadOnlyList<SkillCastConditionBlock> CastConditionBlocks { get; init; } = [];

    /// <summary>First block's condition when exactly one block exists; otherwise null (legacy callers).</summary>
    public SkillCastCondition? CastCondition =>
        CastConditionBlocks.Count == 1 ? CastConditionBlocks[0].Condition : null;

    public bool AppliesAbnormal => AbnormalTimeSeconds > 0;

    public bool IsBuffSkill => AppliesAbnormal && !IsDebuff;

    public bool IsDebuffSkill => AppliesAbnormal && IsDebuff;

    /// <summary>
    /// Instant heal/utility (A1, no abnormal). Distinguished from nukes by <see cref="SkillLevelData.Power"/> == 0
    /// in our datapack (heal power was not imported; attack skills keep non-zero power).
    /// </summary>
    /// <summary>
    /// Mobius <c>IsInstantSupportSkill</c> guard: a skill whose <c>effectPoint</c> is negative is <c>isBad()</c> in
    /// Mobius, i.e. offensive, no matter what its targetType says. Trick (11) / Switch (12) / Confusion (2) /
    /// Forget (1156) are A1 ONE-target skills with power 0 and a negative effectPoint; they must never be treated as
    /// a friendly heal.
    /// </summary>
    public bool IsInstantSupportSkill(int skillLevel)
    {
        if (Passive || IsDebuff || AppliesAbnormal)
            return false;
        if (EffectPointAt(skillLevel) < 0)
            return false;
        if (!IsFriendlyTargetType(TargetType))
            return false;
        if (!TryLevelData(skillLevel, out var data))
            return false;
        return data.Power <= 0;
    }

    public static bool IsFriendlyTargetType(string? targetType)
    {
        if (string.IsNullOrWhiteSpace(targetType))
            return false;
        return targetType.Equals("SELF", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("ONE", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("PARTY_MEMBER", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("SERVITOR", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("PET", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>aCis <c>TARGET_PARTY</c> — caster-centered fan-out within <c>skillRadius</c>.</summary>
    public static bool IsPartyAffectTarget(string? targetType) =>
        !string.IsNullOrWhiteSpace(targetType) &&
        targetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase);

    /// <summary>aCis <c>TARGET_PARTY_MEMBER</c> — one living party mate (or self / own summon).</summary>
    public static bool IsPartyMemberTarget(string? targetType) =>
        !string.IsNullOrWhiteSpace(targetType) &&
        targetType.Equals("PARTY_MEMBER", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// aCis <c>TARGET_CORPSE_CLAN</c> / <c>TARGET_CORPSE_ALLY</c> / <c>TARGET_AURA_CORPSE_MOB</c>: caster-centered
    /// radius — no <c>moveToPawn</c> to one selected corpse (<c>L2Skill.java</c> TARGET_CORPSE_ALLY ~1658).
    /// </summary>
    public static bool IsCasterCenteredCorpseTarget(string? targetType)
    {
        if (string.IsNullOrWhiteSpace(targetType))
            return false;
        return targetType.Equals("CORPSE_CLAN", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("CORPSE_ALLY", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("AURA_CORPSE_MOB", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// aCis <c>TARGET_AREA_CORPSE_MOB</c>: one selected dead <c>Attackable</c> primary, AoE at <c>_skillRadius</c>
    /// (<c>L2Skill.java</c> case TARGET_AREA_CORPSE_MOB ~1873–1907).
    /// </summary>
    public static bool IsAreaCorpseMobTarget(string? targetType) =>
        !string.IsNullOrWhiteSpace(targetType)
        && targetType.Equals("AREA_CORPSE_MOB", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// aCis single-selected corpse: <c>TARGET_CORPSE_MOB</c>, <c>TARGET_AREA_CORPSE_MOB</c>, playable bodies — walk
    /// with <c>maybeMoveToPawn</c> when out of cast range (<c>L2PcInstance.useMagic</c> → <c>AI_INTENTION_CAST</c>).
    /// </summary>
    public static bool IsSingleCorpseApproachTarget(string? targetType)
    {
        if (string.IsNullOrWhiteSpace(targetType))
            return false;
        if (IsCasterCenteredCorpseTarget(targetType))
            return false;
        return targetType.Equals("CORPSE_MOB", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("AREA_CORPSE_MOB", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("CORPSE_PLAYER", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("CORPSE_PET", StringComparison.OrdinalIgnoreCase)
            || targetType.Equals("PC_BODY", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Mobius <c>&lt;player elementSeeds|elementSeed|active_effect_id_lvl&gt;</c> gates (all must pass).</summary>
    public IReadOnlyList<SkillPlayerCondition> PlayerConditions { get; init; } = [];

    /// <summary>Mobius <c>channelingTickInterval</c> in milliseconds (CA1 ticks). 0 = not a channeled skill.</summary>
    public int ChannelingTickMs { get; init; }

    /// <summary>Mobius <c>mpPerChanneling</c> spent on each CA1 tick after the initial consume.</summary>
    public int MpPerChanneling { get; init; }

    /// <summary>Mobius <c>channelingSkillId</c> (CA5 Spell/Battle Force applies this skill to the target).</summary>
    public int ChannelingSkillId { get; init; }

    /// <summary>CA1 ground-damage channels (Volcano / Gehenna). CA5 force channels use <see cref="ChannelingSkillId"/>.</summary>
    public bool IsGroundDamageChannel =>
        OperateType.StartsWith("CA1", StringComparison.OrdinalIgnoreCase) ||
        (ChannelingTickMs > 0 && TargetType.Equals("GROUND", StringComparison.OrdinalIgnoreCase));

    public int MaxLevel => _levels.Length;

    public SkillLevelData LevelData(int level)
    {
        if (level < 1 || level > _levels.Length)
            throw new ArgumentOutOfRangeException(nameof(level));
        return _levels[level - 1];
    }

    public bool TryLevelData(int level, out SkillLevelData data)
    {
        if (level < 1 || level > _levels.Length)
        {
            data = null!;
            return false;
        }

        data = _levels[level - 1];
        return true;
    }
}

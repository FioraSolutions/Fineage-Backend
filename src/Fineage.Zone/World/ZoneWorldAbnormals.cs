using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// Apply a skill abnormal. Debuffs roll Mobius <c>calcEffectSuccess</c> (activateRate × trait resist)
    /// unless <paramref name="force"/> (admin packs). Returns false when resisted (no abnormal written).
    /// </summary>
    bool ApplyAbnormalFromSkill(
        SkillDefinition template,
        SkillLevelData levelData,
        ZoneEntity target,
        long nowUnixMs,
        ZoneEntity? attacker = null,
        bool force = false,
        int? durationSeconds = null)
    {
        if (!force && template.IsDebuff &&
            !RollDebuffLand(attacker, target, template, levelData, out _))
            return false;

        int duration = durationSeconds ?? template.AbnormalTimeSeconds;
        // Independent of the reuse roll: Mobius calcSkillMastery may double the abnormal time.
        if (durationSeconds == null && attacker is { Kind: ZoneEntityKind.Player } && duration > 0)
        {
            var ps = PlayerStats(attacker);
            var attrs = EffectiveAttributes(attacker);
            if (ZoneCombat.RollSkillMastery(
                    Rng(_combatRandom, attacker), ps.SkillCritical, ps.SkillCriticalProbability, attrs.StrBonus, attrs.IntBonus))
                duration *= 2;
        }
        // The land roll already passed; a lower-level same-slot occupant is rejected silently
        // (Mobius EffectList.add returns without initializeEffects) and is not a resist.
        // A live BlockBuffSlot lists abnormal types that must not land. The set is the live
        // abnormals, so the block ends when that abnormal expires.
        if (IncomingSlotBlocked(target, template.AbnormalType))
            return true;
        if (!ZoneAbnormals.Apply(
            target.Abnormals,
            template.SkillId,
            levelData.AbnormalLevel,
            duration,
            nowUnixMs,
            levelData.Level,
            template.AbnormalType,
            effectorObjectId: attacker?.ObjectId ?? 0))
            return true;
        if (target.Abnormals.Count > 0)
            _byId.Join(target, ActiveSets.WithAbnormals);
        FanoutAbnormal(target);
        NoteEmptyBlockSlot(template.SkillId);
        ApplyControlFromSlot(target, template.AbnormalType, attacker);
        ApplyImmobileBuffMovementStop(target);
        return true;
    }

    bool HasImmobileBuffEffect(ZoneEntity entity) => ImmobileEffectRules.IsBuffImmobilized(entity, _skillEffects);

    /// <summary>
    /// Mobius ImmobileBuff / ImmobilePetBuff onStart: <c>clientStopMoving</c> for the bearer and watchers.
    /// Runs only when the live abnormal actually carries the immobile effect (resists and silent slot rejects skip it).
    /// </summary>
    void ApplyImmobileBuffMovementStop(ZoneEntity target)
    {
        if (!HasImmobileBuffEffect(target))
            return;
        long now = NowUnixMs();
        AdvanceMove(target, now);
        target.Intent.QueuedMove = null;
        target.Intent.ClearApproach();
        target.Intent.SitOnArrive = false;
        bool wasMoving = target.MoveActive;
        StopTimedMove(target);
        if (target.Session is { } session)
            SyncSession(target, session);
        if (!wasMoving || NetBridge == null)
            return;
        FanoutStopInPlace(target);
        NotifyOwnerStopInPlace(target);
    }

    /// <summary>Owner-only zero <c>MoveState</c> so the client halts immediately (watchers get <see cref="FanoutStopInPlace"/>).</summary>
    void NotifyOwnerStopInPlace(ZoneEntity player)
    {
        if (player.Session == null || NetBridge == null)
            return;
        NetBridge.FanoutMoveState([player.ObjectId], player.ObjectId, RequireWireGeneration(player),
            player.X, player.Y, player.Z,
            player.X, player.Y, player.Z, player.Running);
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> MissingBlockSlots = new();
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> MissingDebuffLandMetadata = new();

    static void NoteMissingDebuffLandMetadata(int skillId, string detail)
    {
        if (MissingDebuffLandMetadata.TryAdd(skillId, 0))
            ZoneLog.Error($"[debuff-land] {detail}");
    }

    /// <summary>
    /// A live abnormal whose skill carries <c>BlockBuffSlot</c> names the abnormal types that cannot land.
    /// An empty slot list is missing data: it blocks nothing and is logged once per skill id.
    /// </summary>
    bool IncomingSlotBlocked(ZoneEntity target, string incomingSlot)
    {
        if (string.IsNullOrWhiteSpace(incomingSlot))
            return false;
        foreach (var ab in target.Abnormals)
        {
            if (!_skillEffects.TryGet(ab.Id, out var rows))
                continue;
            foreach (var row in rows)
            {
                if (!row.Name.Equals(PlayableAttackRules.BlockBuffSlotEffect, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.IsNullOrWhiteSpace(row.Slot))
                {
                    NoteMissingBlockSlot(ab.Id);
                    continue;
                }
                foreach (var part in row.Slot.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (part.Equals(incomingSlot, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        return false;
    }

    void NoteEmptyBlockSlot(int skillId)
    {
        if (!_skillEffects.TryGet(skillId, out var rows))
            return;
        foreach (var row in rows)
        {
            if (row.Name.Equals(PlayableAttackRules.BlockBuffSlotEffect, StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(row.Slot))
                NoteMissingBlockSlot(skillId);
        }
    }

    static void NoteMissingBlockSlot(int skillId)
    {
        if (MissingBlockSlots.TryAdd(skillId, 0))
            ZoneLog.Error($"[abnormal] skill {skillId} BlockBuffSlot is missing its slot list");
    }

    bool HasEffectAbnormal(ZoneEntity entity, string effectName)
    {
        foreach (var ab in entity.Abnormals)
        {
            if (_skillEffects.TryGet(ab.Id, out var rows) && RowsHave(rows, effectName))
                return true;
        }
        return false;
    }

    /// <summary>Mobius calcEffectSuccess for debuffs; jewelry DefenceTrait lands in <paramref name="traitMod"/>.</summary>
    bool RollDebuffLand(
        ZoneEntity? attacker,
        ZoneEntity target,
        SkillDefinition template,
        SkillLevelData levelData,
        out double chance)
    {
        chance = 100d;
        if (!template.IsDebuff)
            return true;
        if (DebuffLandMetadata.IsGuaranteedLand(template.ActivateRate))
            return true;

        if (DebuffLandMetadata.ValidateLandRateFields(
                template.SkillId,
                template.IsDebuff,
                template.ActivateRate,
                template.BasicProperty,
                template.MaxLevel,
                template.LevelData) is { } missing)
        {
            NoteMissingDebuffLandMetadata(template.SkillId, missing);
            chance = 0d;
            return false;
        }

        double traitMod = ZoneCombat.GeneralResistanceBonus(
            attackTraits: null,
            defenceTraits: TargetDefenceTraits(target),
            trait: template.Trait);

        double mAtkMod = 1d;
        if (template.MagicType == 1 && attacker != null)
            mAtkMod = DebuffMAtkMod(attacker, target);

        chance = ZoneCombat.DebuffLandChance(
            template.ActivateRate,
            template.BasicProperty,
            levelData.MagicLevel,
            template.LvlBonusRate,
            target.Level,
            TargetBaseStat(target, template.BasicProperty),
            traitMod,
            mAtkMod);

        bool landed = ZoneCombat.RollDebuffLand(Rng(_combatRandom, target), chance);
        ZoneHotPathLogs.DebuffLand(
            template.SkillId, levelData.Level, levelData.MagicLevel, template.ActivateRate, template.Trait,
            traitMod, mAtkMod, chance, landed, attacker?.ObjectId ?? 0, target.ObjectId);
        if (!landed)
        {
            if (attacker?.Session != null)
                ShotNotice(attacker.Session, SysMsgResisted,
                    $"{target.Name} has resisted your {template.Name}.");
            else if (target.Session != null)
                ShotNotice(target.Session, SysMsgResisted,
                    $"You have resisted {template.Name}.");
        }
        return landed;
    }

    /// <summary>Player jewelry/set DefenceTrait map; NPC race/weapon traits from the spawn template.</summary>
    IReadOnlyDictionary<string, double>? TargetDefenceTraits(ZoneEntity target) =>
        target.Kind == ZoneEntityKind.Player
            ? PlayerDefenceTraits(target)
            : target.DefenceTraits;

    int TargetBaseStat(ZoneEntity target, string basicProperty)
    {
        if (target.Kind != ZoneEntityKind.Player)
            return 0;
        return basicProperty.ToUpperInvariant() switch
        {
            "STR" => EffectiveStr(target),
            "DEX" => EffectiveDex(target),
            "CON" => EffectiveCon(target),
            "INT" => EffectiveAttributes(target).Int,
            "MEN" => EffectiveMen(target),
            "WIT" => EffectiveAttributes(target).Wit,
            _ => 0
        };
    }

    /// <summary>Mobius calcEffectSuccess mAtkMod for magic debuffs: sqrt(mAtk)/mDef·11 (no BSS yet).</summary>
    double DebuffMAtkMod(ZoneEntity attacker, ZoneEntity target)
    {
        double mAtk = attacker.Kind == ZoneEntityKind.Player
            ? PlayerStats(attacker).MAtk
            : Math.Max(1d, attacker.MAtk);
        double mDef = target.Kind == ZoneEntityKind.Player
            ? PlayerStats(target).MDef
            : Math.Max(1d, target.MDef > 0 ? target.MDef : target.Level * 30d);
        return Math.Sqrt(Math.Max(0, mAtk)) / Math.Max(1d, mDef) * 11d;
    }

    void ApplyAbnormalPlaytest(
        ZoneEntity target,
        int effectId,
        int value,
        int durationSeconds,
        long nowUnixMs)
    {
        ZoneAbnormals.Apply(target.Abnormals, effectId, value, durationSeconds, nowUnixMs);
        if (target.Abnormals.Count > 0)
            _byId.Join(target, ActiveSets.WithAbnormals);
        FanoutAbnormal(target);
    }
}

using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// Apply a skill abnormal. Debuffs roll pinned aCis <c>calcSkillSuccess</c> / <c>calcEffectSuccess</c>
    /// unless <paramref name="force"/> (admin packs). Returns false when resisted (no abnormal written).
    /// </summary>
    bool ApplyAbnormalFromSkill(
        SkillDefinition template,
        SkillLevelData levelData,
        ZoneEntity target,
        long nowUnixMs,
        ZoneEntity? attacker = null,
        bool force = false,
        int? durationSeconds = null,
        double? debuffMAtkOverride = null)
    {
        if (!force && template.IsDebuff &&
            !RollDebuffLand(attacker, target, template, levelData, out _, debuffMAtkOverride))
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

    /// <summary>aCis <c>calcSkillSuccess</c> / <c>calcEffectSuccess</c> for debuffs.</summary>
    bool RollDebuffLand(
        ZoneEntity? attacker,
        ZoneEntity target,
        SkillDefinition template,
        SkillLevelData levelData,
        out double chance,
        double? debuffMAtkOverride = null)
    {
        chance = 100d;
        if (!template.IsDebuff)
            return true;
        if (AcisDebuffLandPath.IsGuaranteed(template))
            return true;

        if (DebuffLandMetadata.ValidateLandRateFields(template) is { } missing)
        {
            NoteMissingDebuffLandMetadata(template.SkillId, missing);
            chance = 0d;
            return false;
        }

        string? effectType;
        double baseChance;
        bool nullTypePlain = false;
        if (AcisDebuffLandPath.UsesPerEffectLand(template)
            && AcisDebuffLandPath.PrimaryLandTemplate(template) is { } landTpl)
        {
            effectType = landTpl.ResolvedEffectType;
            baseChance = landTpl.ResolvedEffectPower ?? 0;
        }
        else
        {
            effectType = template.EffectType;
            baseChance = template.EffectPowerAt(levelData.Level);
            nullTypePlain = string.IsNullOrWhiteSpace(effectType);
        }

        byte shld = RollDebuffShieldDefense(attacker, target, template);
        bool bss = false;
        double mAtk = 1d;
        double mDef = ResolveDebuffLandMDef(attacker, target, template, ref mAtk, ref bss, debuffMAtkOverride);
        bool isMagic = template.MagicType == 1;
        int attackerLevel = attacker?.Level ?? levelData.MagicLevel;
        var (targetCon, targetMen) = TargetConMen(target);
        double vuln = TargetAcisVulnMultiplier(target, effectType, template.Trait);

        bool raidRelated = target.Kind == ZoneEntityKind.Npc
            && (target.NpcType is "RaidBoss" or "GrandBoss" || target.RaidMinion);
        int raidRoll = raidRelated ? Rng(_combatRandom, target).Next(1000) : -1;
        var req = new ZoneCombat.AcisDebuffLandRequest(
            BaseChance: baseChance,
            EffectType: effectType,
            IsMagic: isMagic,
            AttackerLevel: attackerLevel,
            TargetLevel: target.Level,
            MagicLevel: levelData.MagicLevel,
            LevelDepend: template.LevelDepend ?? 0,
            TargetCon: targetCon,
            TargetMen: targetMen,
            MAtk: mAtk,
            MDef: mDef,
            Bss: bss,
            IgnoreResists: template.IgnoreResists,
            VulnMultiplier: vuln,
            ShieldDefense: shld,
            RaidRelated: raidRelated,
            RaidDebuffRollPermille: raidRoll,
            Bonuses: PlayerClasses.StatBonuses,
            NullTypePlainRoll: nullTypePlain);

        chance = ZoneCombat.AcisDebuffLandChancePercent(in req);
        bool landed = ZoneCombat.RollAcisDebuffLand(Rng(_combatRandom, target), chance);
        ZoneHotPathLogs.DebuffLand(
            template.SkillId, levelData.Level, levelData.MagicLevel, (int)baseChance, template.Trait,
            vuln, mAtk / Math.Max(1, mDef), chance, landed, attacker?.ObjectId ?? 0, target.ObjectId);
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

    byte RollDebuffShieldDefense(ZoneEntity? attacker, ZoneEntity target, SkillDefinition template)
    {
        if (attacker == null || target.Kind != ZoneEntityKind.Player)
            return ZoneCombat.AcisShieldFailed;
        var ps = PlayerStats(target);
        double rate = ShieldRateInArc(target, attacker, ps.ShieldRate, ps.ShieldDefAngle);
        if (rate <= 0)
            return ZoneCombat.AcisShieldFailed;
        bool bow = false; // skill ignore shield not ported on all rows yet
        var result = ZoneCombat.RollShield(Rng(_combatRandom, target), rate, bow);
        return result switch
        {
            ZoneCombat.ShieldResult.Perfect => ZoneCombat.AcisShieldPerfect,
            ZoneCombat.ShieldResult.Block => ZoneCombat.AcisShieldSucceed,
            _ => ZoneCombat.AcisShieldFailed
        };
    }

    (int Con, int Men) TargetConMen(ZoneEntity target)
    {
        if (target.Kind == ZoneEntityKind.Player)
        {
            var a = EffectiveAttributes(target);
            return (a.Con, a.Men);
        }
        return (NpcCatalog.DefaultCon, NpcCatalog.DefaultMen);
    }

    /// <summary>
    /// aCis <c>calcSkillVulnerability</c> from vuln stats plus Mobius jewellery <c>defenceTraits</c> still on passives.
    /// </summary>
    double TargetAcisVulnMultiplier(ZoneEntity target, string? effectType, string trait)
    {
        double mul = 1d;
        var mods = StatMods(target);
        if (ZoneCombat.AcisVulnStatForEffectType(effectType) is { } vulnStat)
            mul = mods.Apply(vulnStat, 1d);
        string? traitKey = ZoneCombat.DefenceTraitKeyForEffectType(effectType);
        if (string.IsNullOrEmpty(traitKey) && !string.IsNullOrWhiteSpace(trait))
            traitKey = trait.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(traitKey))
        {
            mul *= ZoneCombat.GeneralResistanceBonus(
                null,
                TargetDefenceTraits(target),
                traitKey);
        }
        return mul;
    }

    IReadOnlyDictionary<string, double>? TargetDefenceTraits(ZoneEntity target) =>
        target.Kind == ZoneEntityKind.Player
            ? PlayerDefenceTraits(target)
            : target.DefenceTraits;

    /// <summary>
    /// Resolve caster M.Atk (including NPC spirit ×2 on base) and target M.Def for aCis land rate. Logs when M.Def is missing on NPCs.
    /// </summary>
    double ResolveDebuffLandMDef(
        ZoneEntity? attacker,
        ZoneEntity target,
        SkillDefinition template,
        ref double mAtk,
        ref bool bss,
        double? debuffMAtkOverride = null)
    {
        mAtk = 1d;
        bss = false;
        if (debuffMAtkOverride is > 0)
        {
            mAtk = debuffMAtkOverride.Value;
        }
        else if (template.MagicType != 1 || attacker == null)
        {
            if (target.Kind == ZoneEntityKind.Player)
                return PlayerStats(target).MDef;
            if (target.MDef > 0)
                return target.MDef;
            ZoneLog.Error(
                $"[debuff-land] target npc {target.NpcId} object {target.ObjectId} missing mDef for skill {template.SkillId}");
            return 1d;
        }
        else if (attacker.Kind == ZoneEntityKind.Player)
        {
            mAtk = PlayerStats(attacker).MAtk;
            bss = attacker.EffectSpiritshotCharge == 2;
        }
        else
        {
            double shotMul = attacker.NpcSpiritshotCharged
                ? ZoneCombat.SpiritshotMAtkMultiplier(1)
                : 1d;
            mAtk = Math.Max(1d, attacker.MAtk) * shotMul;
        }

        if (target.Kind == ZoneEntityKind.Player)
            return Math.Max(1d, PlayerStats(target).MDef);
        if (target.MDef > 0)
            return target.MDef;
        ZoneLog.Error(
            $"[debuff-land] target npc {target.NpcId} object {target.ObjectId} missing mDef for skill {template.SkillId}");
        return 1d;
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

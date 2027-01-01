using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    readonly AcisSkillEffectStackCatalog _acisEffectStack = AcisSkillEffectStackCatalog.LoadDefault();

    internal EffectListSlotPolicy.SkillResolver TestAbnormalSkillResolver => AbnormalSkillResolver;

    EffectListSlotPolicy.SkillResolver AbnormalSkillResolver => new(
        id => _game.Skills.Find(id)?.IsDebuff ?? false,
        id => _game.Skills.Find(id) is { } t && IsToggleSkill(t),
        id =>
        {
            if (_acisEffectStack.TryGet(id, 1, out var row) && row.AcisSkillType.Length > 0)
                return row.AcisSkillType;
            return _game.Skills.Find(id)?.AcisSkillType ?? "";
        });
    /// <summary>
    /// Apply a skill abnormal. Debuffs roll pinned aCis <c>calcSkillSuccess</c> / <c>calcEffectSuccess</c>
    /// unless <paramref name="force"/> (admin packs). Returns false when resisted (no abnormal written).
    /// </summary>
    internal bool TestApplyAbnormalFromSkill(
        SkillDefinition template,
        SkillLevelData levelData,
        ZoneEntity target,
        long nowUnixMs,
        ZoneEntity? attacker = null,
        bool force = false) =>
        ApplyAbnormalFromSkill(template, levelData, target, nowUnixMs, attacker, force);

    bool ApplyAbnormalFromSkill(
        SkillDefinition template,
        SkillLevelData levelData,
        ZoneEntity target,
        long nowUnixMs,
        ZoneEntity? attacker = null,
        bool force = false,
        int? durationSeconds = null,
        double? debuffMAtkOverride = null,
        byte? shieldDefenseOverride = null,
        bool acisReflectedDamageEffects = false)
    {
        if (template.IsDebuff && target.Kind == ZoneEntityKind.Player && IsPlayerSpawnShielded(target))
            return false;
        if (!force && template.IsDebuff && AcisDebuffLandCatalog.ServerForceApply(template.SkillId))
            force = true;
        if (!force && template.IsDebuff &&
            !RollDebuffLand(attacker, target, template, levelData, out _, debuffMAtkOverride, shieldDefenseOverride,
                acisReflectedDamageEffects: acisReflectedDamageEffects))
            return false;

        int duration = durationSeconds ?? template.AbnormalTimeSeconds;
        // aCis L2Skill.getEffects: separate calcSkillMastery roll doubles effect period (L2Effect constructor).
        if (durationSeconds == null && attacker is { Kind: ZoneEntityKind.Player } && duration > 0)
        {
            var ps = PlayerStats(attacker);
            var attrs = EffectiveAttributes(attacker);
            if (ZoneCombat.RollSkillMastery(
                    Rng(_combatRandom, attacker),
                    ps.SkillMastery,
                    ZoneCombat.IsMageClass(attacker.ClassId),
                    attrs.StrBonus,
                    attrs.IntBonus,
                    template))
                duration *= 2;
        }
        // aCis CharEffectList: a weaker same-stackOrder buff is suspended (not a resist). BlockBuffSlot still
        // consumes a cast that never writes an icon.
        RunDispelBySlotProbabilityOnLand(target, template.SkillId, levelData.Level, attacker);
        if (IncomingSlotBlocked(target, template, levelData))
            return true;
        int divine = 0;
        if (target.Kind == ZoneEntityKind.Player)
            target.KnownSkills.TryGetValue(EffectListSlotPolicy.DivineInspirationSkillId, out divine);
        var applyArgs = ZoneAbnormalApplyArgs.FromCatalog(
            _acisEffectStack,
            template.SkillId,
            levelData.Level,
            levelData.AbnormalLevel,
            duration,
            nowUnixMs,
            template.AbnormalType,
            attacker?.ObjectId ?? 0,
            template,
            AbnormalSkillResolver,
            EffectListSlotPolicy.MaxBuffCount(divine),
            _herbs.IsHerbSkill(template.SkillId),
            isSevenSigns: false);
        if (!ZoneAbnormals.Apply(target.Abnormals, applyArgs))
            return true;
        if (TryFindAbnormal(target, template.SkillId, out var applied))
        {
            InitMdotOnAbnormal(applied, template.SkillId, levelData.Level, nowUnixMs);
            InitHotOnAbnormal(applied, template.SkillId, levelData.Level, nowUnixMs);
        }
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
        SyncImmobilizeMovementHalt(target);
    }

    /// <summary>
    /// Mobius <c>clientStopMoving</c> on immobilize: advance to the server anchor, clear intent, owner
    /// <c>ActionFailed</c> + zero <c>MoveState</c> when the pawn was moving.
    /// </summary>
    internal void SyncImmobilizeMovementHalt(ZoneEntity target)
    {
        long now = NowUnixMs();
        AdvanceMove(target, now);
        target.Intent.QueuedMove = null;
        target.Intent.ClearApproach();
        target.Intent.SitOnArrive = false;
        bool wasMoving = target.MoveActive;
        StopTimedMove(target);
        if (target.Session is { } session)
            SyncSession(target, session);
        NotifyOwnerActionFailed(target);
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
    bool IncomingSlotBlocked(ZoneEntity target, SkillDefinition template, SkillLevelData levelData)
    {
        foreach (var ab in target.Abnormals)
        {
            if (!BlockBuffSlotPolicy.BlockerAbnormalIsActive(ab, AbnormalSkillResolver))
                continue;
            if (!_skillEffects.TryGet(ab.Id, out var rows))
                continue;
            foreach (var row in rows)
            {
                if (row.Name.Equals(PlayableAttackRules.BlockBuffSlotEffect, StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrWhiteSpace(row.Slot))
                    NoteMissingBlockSlot(ab.Id);
            }
        }

        return BlockBuffSlotPolicy.IsBuffBlocked(
            target.Abnormals,
            template.SkillId,
            levelData.Level,
            template.AbnormalType,
            template.IsDebuff,
            _skillEffects,
            _acisEffectStack,
            AbnormalSkillResolver);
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

    internal bool TestRollDebuffLand(
        ZoneEntity? attacker,
        ZoneEntity target,
        SkillDefinition template,
        SkillLevelData levelData,
        out double chance,
        double? debuffMAtkOverride = null,
        byte? shieldDefenseOverride = null,
        int? raidRollOverride = null,
        Random? testRng = null,
        bool acisReflectedDamageEffects = false) =>
        RollDebuffLand(attacker, target, template, levelData, out chance, debuffMAtkOverride,
            shieldDefenseOverride, raidRollOverride, testRng, resistNotices: false,
            acisReflectedDamageEffects: acisReflectedDamageEffects);

    /// <summary>aCis <c>calcSkillSuccess</c> then per-template <c>calcEffectSuccess</c> for debuffs.</summary>
    bool RollDebuffLand(
        ZoneEntity? attacker,
        ZoneEntity target,
        SkillDefinition template,
        SkillLevelData levelData,
        out double chance,
        double? debuffMAtkOverride = null,
        byte? shieldDefenseOverride = null,
        int? raidRollOverride = null,
        Random? testRng = null,
        bool resistNotices = true,
        bool acisReflectedDamageEffects = false)
    {
        chance = 100d;
        var rng = testRng ?? Rng(_combatRandom, target);
        if (!template.IsDebuff)
            return true;
        if (AcisDebuffLandPath.IsGuaranteed(template))
            return true;
        if (AcisDebuffLandCatalog.ServerForceApply(template.SkillId))
            return true;

        if (DebuffLandMetadata.ValidateLandRateFields(template) is { } missing)
        {
            NoteMissingDebuffLandMetadata(template.SkillId, missing);
            chance = 0d;
            return false;
        }

        byte shld = acisReflectedDamageEffects
            ? (byte)0
            : shieldDefenseOverride.HasValue
                ? shieldDefenseOverride.Value
                : RollDebuffShieldDefense(attacker, target, template);
        if (!acisReflectedDamageEffects && shld == ZoneCombat.AcisShieldPerfect)
        {
            chance = 0d;
            return false;
        }

        if (!TryResolveDebuffLandStats(attacker, target, template, debuffMAtkOverride,
                out double mAtk, out double mDef, out bool bss))
        {
            chance = 0d;
            return false;
        }

        if (Cubics.Action(template.SkillId) is { Debuff: true })
            return RollCubicDebuffLand(attacker, target, template, levelData, rng, ref chance,
                mAtk, mDef, shieldDefense: shld, raidRollOverride, resistNotices);

        bool isMagic = template.MagicType == 1;
        int attackerLevel = attacker?.Level ?? levelData.MagicLevel;
        var (targetCon, targetMen) = TargetConMen(target);
        double elemental = AcisDebuffLandElementalSqrtMultiplier(attacker, target, template);
        bool raidRelated = target.Kind == ZoneEntityKind.Npc
            && (target.NpcType is "RaidBoss" or "GrandBoss" || target.RaidMinion);
        int raidRoll = raidRollOverride ?? (raidRelated ? rng.Next(1000) : -1);

        // aCis Pdam/Mdam/Blow reflected getEffects(target,caster): no calcSkillSuccess; per-effectPower rolls only.
        // Raid gate on per-effect rolls is unchanged (Fineage keeps calcRaidAffected there when enabled).
        bool rollSkill = !acisReflectedDamageEffects
            && AcisDebuffLandCatalog.RollsSkillSuccess(template)
            && Cubics.Action(template.SkillId) is not { Debuff: true };
        bool perEffect = AcisDebuffLandPath.UsesPerEffectLand(template);

        if (rollSkill)
        {
            string? skillEffectType = template.EffectType;
            double skillBase = template.EffectPowerAt(levelData.Level);
            bool nullSkillType = string.IsNullOrWhiteSpace(skillEffectType);
            double vuln = TargetAcisVulnMultiplier(target, skillEffectType, template.Trait, elemental);
            var req = BuildDebuffLandRequest(
                skillBase, skillEffectType, nullSkillType, isMagic, attackerLevel, levelData, template,
                target, targetCon, targetMen, mAtk, mDef, bss, vuln, shld, raidRelated, raidRoll);
            chance = ZoneCombat.CalcSkillSuccessChancePercent(in req);
            if (!ZoneCombat.RollAcisDebuffLand(rng, chance))
            {
                if (resistNotices)
                    NotifyDebuffResist(attacker, target, template);
                return false;
            }
            if (!perEffect)
                return true;
        }

        if (perEffect)
        {
            int effectRolls = 0;
            bool appliedEffectLanded = false;
            bool skippedNonAppliedEffects = false;
            foreach (var landTpl in template.LandEffectTemplates)
            {
                if (landTpl.ResolvedEffectPower is not > 0 ||
                    string.IsNullOrWhiteSpace(landTpl.ResolvedEffectType))
                    continue;
                string effectType = landTpl.ResolvedEffectType!;
                if (!AcisDebuffLandPath.LandEffectDecidesApply(template, effectType))
                {
                    skippedNonAppliedEffects = true;
                    continue;
                }
                effectRolls++;
                double baseChance = landTpl.ResolvedEffectPower!.Value;
                double vuln = TargetAcisVulnMultiplier(target, effectType, template.Trait, elemental);
                var req = BuildDebuffLandRequest(
                    baseChance, effectType, false, isMagic, attackerLevel, levelData, template,
                    target, targetCon, targetMen, mAtk, mDef, bss, vuln, shld, raidRelated: false, raidRoll: -1);
                chance = ZoneCombat.CalcEffectSuccessChancePercent(in req);
                bool landed = ZoneCombat.RollAcisDebuffLand(rng, chance);
                appliedEffectLanded = landed;
                ZoneHotPathLogs.DebuffLand(
                    template.SkillId, levelData.Level, levelData.MagicLevel, (int)baseChance, template.Trait,
                    vuln, mAtk / Math.Max(1, mDef), chance, landed, attacker?.ObjectId ?? 0, target.ObjectId);
            }
            if (effectRolls == 0)
            {
                if (skippedNonAppliedEffects)
                {
                    if (acisReflectedDamageEffects)
                        return true;
                    chance = 0d;
                    if (resistNotices)
                        NotifyDebuffResist(attacker, target, template);
                    return false;
                }
                return true;
            }
            if (!appliedEffectLanded)
            {
                if (resistNotices)
                    NotifyDebuffResist(attacker, target, template);
                return false;
            }
            return true;
        }

        if (!rollSkill)
        {
            if (acisReflectedDamageEffects)
                return true;
            string? effectType = template.EffectType;
            double baseChance = template.EffectPowerAt(levelData.Level);
            bool nullTypePlain = string.IsNullOrWhiteSpace(effectType);
            double vuln = TargetAcisVulnMultiplier(target, effectType, template.Trait, elemental);
            var req = BuildDebuffLandRequest(
                baseChance, effectType, nullTypePlain, isMagic, attackerLevel, levelData, template,
                target, targetCon, targetMen, mAtk, mDef, bss, vuln, shld,
                rollSkill ? false : raidRelated, rollSkill ? -1 : raidRoll);
            chance = ZoneCombat.CalcEffectSuccessChancePercent(in req);
            bool landed = ZoneCombat.RollAcisDebuffLand(rng, chance);
            ZoneHotPathLogs.DebuffLand(
                template.SkillId, levelData.Level, levelData.MagicLevel, (int)baseChance, template.Trait,
                vuln, mAtk / Math.Max(1, mDef), chance, landed, attacker?.ObjectId ?? 0, target.ObjectId);
            if (!landed && resistNotices)
                NotifyDebuffResist(attacker, target, template);
            return landed;
        }

        return true;
    }

    /// <summary>aCis <c>calcCubicSkillSuccess</c>: raid gate + one land roll (no skill-then-effect double roll).</summary>
    bool RollCubicDebuffLand(
        ZoneEntity? attacker,
        ZoneEntity target,
        SkillDefinition template,
        SkillLevelData levelData,
        Random rng,
        ref double chance,
        double mAtk,
        double mDef,
        byte shieldDefense,
        int? raidRollOverride,
        bool resistNotices)
    {
        if (CubicSkillReflectBlocksLand(rng, target, template))
        {
            chance = 0d;
            if (resistNotices)
                NotifyDebuffResist(attacker, target, template);
            return false;
        }

        int attackerLevel = attacker?.Level ?? levelData.MagicLevel;
        var (targetCon, targetMen) = TargetConMen(target);
        double elemental = AcisDebuffLandElementalSqrtMultiplier(attacker, target, template);
        bool raidRelated = target.Kind == ZoneEntityKind.Npc
            && (target.NpcType is "RaidBoss" or "GrandBoss" || target.RaidMinion);
        int raidRoll = raidRollOverride ?? (raidRelated ? rng.Next(1000) : -1);

        string? effectType = template.EffectType;
        double baseChance = template.EffectPowerAt(levelData.Level);
        bool nullTypePlain = string.IsNullOrWhiteSpace(effectType);
        double vuln = TargetAcisVulnMultiplier(target, effectType, template.Trait, elemental);
        var req = BuildDebuffLandRequest(
            baseChance, effectType, nullTypePlain, true, attackerLevel, levelData, template,
            target, targetCon, targetMen, mAtk, mDef, bss: false, vuln, shieldDefense, raidRelated, raidRoll);
        chance = ZoneCombat.CalcSkillSuccessChancePercent(in req);
        bool landed = ZoneCombat.RollAcisDebuffLand(rng, chance);
        ZoneHotPathLogs.DebuffLand(
            template.SkillId, levelData.Level, levelData.MagicLevel, (int)baseChance, template.Trait,
            vuln, mAtk / Math.Max(1, mDef), chance, landed, attacker?.ObjectId ?? 0, target.ObjectId);
        if (!landed && resistNotices)
            NotifyDebuffResist(attacker, target, template);
        return landed;
    }

    /// <summary>aCis <c>calcCubicSkillSuccess</c>: any <c>calcSkillReflect</c> result blocks the cubic debuff on the target.</summary>
    bool CubicSkillReflectBlocksLand(Random rng, ZoneEntity target, SkillDefinition skill)
    {
        var reflect = ZoneCombat.CalcSkillReflect(rng, BuildAcisSkillReflectRequest(target, skill));
        return ZoneCombat.SkillReflectBlocksEffect(reflect);
    }

    ZoneCombat.AcisSkillReflectRequest BuildAcisSkillReflectRequest(ZoneEntity target, SkillDefinition skill)
    {
        var mods = StatMods(target);
        bool isMagic = skill.MagicType == 1;
        return new ZoneCombat.AcisSkillReflectRequest(
            skill.IgnoreResists,
            skill.CanBeReflected,
            isMagic,
            skill.AcisCastRange,
            skill.AcisSkillType,
            mods.Apply(CombatStat.ReflectSkillPhysic, 0d),
            mods.Apply(CombatStat.ReflectSkillMagic, 0d),
            mods.Apply(CombatStat.VengeancePdam, 0d),
            mods.Apply(CombatStat.VengeanceMdam, 0d));
    }

    void NotifyDebuffResist(ZoneEntity? attacker, ZoneEntity target, SkillDefinition template)
    {
        if (attacker?.Session != null)
            ShotNotice(attacker.Session, SysMsgResisted,
                $"{target.Name} has resisted your {template.Name}.");
        else if (target.Session != null)
            ShotNotice(target.Session, SysMsgResisted,
                $"You have resisted {template.Name}.");
    }

    ZoneCombat.AcisDebuffLandRequest BuildDebuffLandRequest(
        double baseChance,
        string? effectType,
        bool nullTypePlain,
        bool isMagic,
        int attackerLevel,
        SkillLevelData levelData,
        SkillDefinition template,
        ZoneEntity target,
        int targetCon,
        int targetMen,
        double mAtk,
        double mDef,
        bool bss,
        double vuln,
        byte shld,
        bool raidRelated,
        int raidRoll,
        double elemental = 1d) =>
        new(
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
            NullTypePlainRoll: nullTypePlain,
            ElementalMultiplier: elemental);

    double AcisDebuffLandElementalSqrtMultiplier(ZoneEntity? attacker, ZoneEntity target, SkillDefinition template)
    {
        if (string.IsNullOrWhiteSpace(template.Element))
            return 1d;
        return ZoneCombat.AcisElementalLandSqrtMultiplier(attacker, target, template.Element, StatMods, p => PlayerStats(p));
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
        if (target.NpcId > 0 && NpcMaterializeCatalog.ById.TryGetValue(target.NpcId, out var npcTpl))
            return (npcTpl.Con, npcTpl.Men);
        return (NpcCatalog.DefaultCon, NpcCatalog.DefaultMen);
    }

    /// <summary>aCis <c>calcSkillVulnerability</c>: vuln stat per effect type (DEBUFF never uses trait fallback).</summary>
    double TargetAcisVulnMultiplier(ZoneEntity target, string? effectType, string trait, double elementalSqrtMul = 1d)
    {
        double mul = 1d;
        var mods = StatMods(target);
        if (ZoneCombat.AcisVulnStatForEffectType(effectType) is { } vulnStat)
            mul = mods.Apply(vulnStat, 1d);
        string type = (effectType ?? "").Trim().ToUpperInvariant();
        if (type is not ("DEBUFF" or "WEAKNESS"))
        {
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
        }
        return mul * elementalSqrtMul;
    }

    IReadOnlyDictionary<string, double>? TargetDefenceTraits(ZoneEntity target) =>
        target.Kind == ZoneEntityKind.Player
            ? PlayerDefenceTraits(target)
            : target.DefenceTraits;

    /// <summary>Resolve caster M.Atk/BSS and target M.Def for aCis land rate (plain NPC spiritshots do not boost land chance).</summary>
    bool TryResolveDebuffLandStats(
        ZoneEntity? attacker,
        ZoneEntity target,
        SkillDefinition template,
        double? debuffMAtkOverride,
        out double mAtk,
        out double mDef,
        out bool bss)
    {
        mAtk = 1d;
        mDef = 1d;
        bss = false;
        if (debuffMAtkOverride is > 0)
        {
            mAtk = debuffMAtkOverride.Value;
            bss = false;
        }
        else if (template.MagicType == 1 && attacker != null)
        {
            if (attacker.Kind == ZoneEntityKind.Player)
            {
                mAtk = PlayerStats(attacker).MAtk;
                bss = attacker.EffectSpiritshotCharge == 2;
            }
            else
            {
                mAtk = StatMods(attacker).Apply(CombatStat.MAtk, Math.Max(1d, attacker.MAtk));
                bss = attacker.EffectSpiritshotCharge == 2;
            }
        }

        if (target.Kind == ZoneEntityKind.Player)
        {
            mDef = Math.Max(1d, PlayerStats(target).MDef);
            return true;
        }
        if (target.MDef > 0)
        {
            mDef = StatMods(target).Apply(CombatStat.MDef, target.MDef);
            return true;
        }
        ZoneLog.Error(
            $"[debuff-land] target npc {target.NpcId} object {target.ObjectId} missing mDef for skill {template.SkillId}");
        return false;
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

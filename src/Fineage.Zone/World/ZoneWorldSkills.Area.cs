using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>affectRange</c>: per-rank table or template scalar when present, else 200 for AURA/AREA.</summary>
    static int ResolveAffectRange(SkillDefinition template, int skillLevel)
    {
        if (template.AffectRangeAt(skillLevel) > 0)
            return template.AffectRangeAt(skillLevel);
        // skills.json historically stored Mobius effectRange (escape) on some AREA skills (Poisonous Cloud 200).
        if (template.EffectRange > 0 && template.EffectRange <= 400)
            return template.EffectRange;
        return 200;
    }

    void ApplyAreaDebuff(
        ZoneEntity caster,
        ZoneEntity center,
        SkillDefinition template,
        SkillLevelData levelData,
        long nowUnixMs,
        int affectRange)
    {
        if (center.Dead || center.CurHp <= 0)
            return;
        int hate = Math.Max(1, Math.Abs(levelData.Power));
        foreach (var entity in _byId.Values)
        {
            if (entity.Dead || entity.CurHp <= 0)
                continue;
            if (!IsAttackable(caster, entity))
                continue;
            // Mobius area offensive skills skip players that are not auto-attackable (white, party mates) unless
            // they are the target the caster picked; peace zones protect splash victims too.
            if (entity.Kind == ZoneEntityKind.Player && entity.ObjectId != center.ObjectId &&
                (!PlayerAutoAttackable(caster, entity) || (caster.Session != null &&
                    PeacePlayableRefused(caster.Session, caster, entity, notify: false))))
                continue;
            if (!ZoneCombat.InCastRange(center.X, center.Y, entity.X, entity.Y, affectRange))
                continue;
            if (entity.ObjectId != center.ObjectId &&
                entity.ObjectId != caster.ObjectId &&
                !VisibleTo(caster.ObjectId, entity.ObjectId))
                continue;
            FlagHostileSkillPvP(caster, entity, nowUnixMs);
            var victim = ResolveHostileAffectVictim(caster, entity, template, Rng(_combatRandom, caster),
                out ZoneCombat.AcisSkillReflect reflect);
            bool reflected = !ReferenceEquals(victim, entity);
            if (!ApplyAbnormalFromSkill(template, levelData, victim, nowUnixMs, attacker: caster))
                continue;
            if (reflected)
                NotifyReflectedSkillEffect(caster, template);
            if (entity.Kind == ZoneEntityKind.Npc)
                AddHate(entity, caster, hate: hate);
        }
    }

    /// <summary>
    /// Mobius Cancellation / DispelByCategory: hostile cast that strips buffs (not a heal / buff).
    /// </summary>
    string? TrySkillUseCancel(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now,
        SkillEffectCatalog.Effect dispel)
    {
        int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        if (targetId <= 0)
            return SkillProtocol.Target;
        if (!_byId.TryGetValue(targetId, out var target))
            return SkillProtocol.Target;
        if (!IsAttackable(player, target))
            return SkillProtocol.Target;
        if (!request.CtrlPressed && NeedsForce(player, target))
            return null;
        if (HostilePlayableRefused(session, player, target, badSkill: true) ||
            SiegeFriendRefused(session, player, target) ||
            PeacePlayableRefused(session, player, target))
            return null;
        if (!VisibleTo(player.ObjectId, targetId))
            return SkillProtocol.Target;
        if (!TryEnsureHostileSkillRange(session, player, target, request, template, now, out var rangeError))
            return rangeError;
        if (target.Kind == ZoneEntityKind.Player && IsPlayerSpawnShielded(target))
            return null;
        // Mobius callSkill: a negative skill on a playable flags the caster (landing or resisted).
        UpdatePvPStatus(player, target, now);

        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus);
        // Mobius onMagicFinalizer: Cancellation is isBad() (negative effectPoint, non-SELF) → attack stance.
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        SetPlayerCombatTarget(session, player, target);
        if (levelData.MagicLevel <= 0)
            throw new InvalidOperationException(
                $"skill {request.SkillId} lv{levelData.Level} missing magicLevel for calcCancelSuccess");
        int cancelMl = levelData.MagicLevel;
        if (string.IsNullOrWhiteSpace(dispel.Slot))
            throw new InvalidOperationException($"skill {request.SkillId} DispelByCategory missing slot");
        if (dispel.Rate <= 0)
            throw new InvalidOperationException($"skill {request.SkillId} DispelByCategory missing rate");
        if (dispel.Max <= 0)
            throw new InvalidOperationException($"skill {request.SkillId} DispelByCategory missing max");
        int skillId = request.SkillId;
        ScheduleEffect(player, target, template, level, now, hitMs, (t, _) =>
        {
            if (t.Kind == ZoneEntityKind.Player && IsPlayerSpawnShielded(t))
                return;
            int removed = ApplyDispelByCategoryForSkill(player, t, skillId, cancelMl);
            if (removed > 0)
            {
                RefreshRunSpeed(t);
                FanoutAbnormal(t);
            }
            if (t.Kind == ZoneEntityKind.Npc)
                AddHate(t, player, hate: Math.Max(1, removed * 10));
        });
        return null;
    }

    /// <summary>
    /// aCis <c>Manadam</c> / MANADAM <c>MagicalAttackMp</c>: drain MP on hit using <see cref="ZoneCombat.CalcAcisManaDam"/>
    /// when <see cref="SkillDefinition.IsAcisManaDam"/>; otherwise flat <see cref="SkillLevelData.Power"/>.
    /// </summary>
    int ApplyMagicalAttackMpDrain(ZoneEntity caster, ZoneEntity target, SkillDefinition template, int level)
    {
        if (target.Dead || target.CurMp <= 0)
            return 0;
        if (!template.TryLevelData(level, out var levelData))
            return 0;

        double mAtk = caster.Kind == ZoneEntityKind.Player
            ? PlayerStats(caster).MAtkPrecise
            : StatMods(caster).Apply(CombatStat.MAtk, Math.Max(1d, caster.MAtk));
        double mDef = target.Kind == ZoneEntityKind.Player
            ? Math.Max(1d, PlayerStats(target).MDef)
            : StatMods(target).Apply(CombatStat.MDef, target.MDef > 0 ? target.MDef : Math.Max(1, target.Level) * 30d);
        int spirit = caster.Kind == ZoneEntityKind.Player ? caster.SpiritshotCharge : 0;
        double damage = template.IsAcisManaDam
            ? ZoneCombat.CalcAcisManaDam(mAtk, mDef, Math.Max(1, target.MaxMp), levelData.Power, spirit)
            : Math.Max(0, levelData.Power);
        if (damage <= 0)
            return 0;
        int burned = (int)Math.Min(target.CurMp, damage);
        if (burned <= 0)
            return 0;
        target.CurMp = Math.Max(0, target.CurMp - burned);
        FanoutVitals(target, new StatusUpdateMsg
        {
            ObjectId = target.ObjectId,
            WireGeneration = RequireWireGeneration(target),
            AttributeIds = [InterludeStatus.CurMp, InterludeStatus.MaxMp],
            Values = [target.CurMp, target.MaxMp]
        });
        if (target.Kind == ZoneEntityKind.Npc)
            AddHate(target, caster, hate: Math.Max(1, burned));
        return burned;
    }

    /// <summary>Mobius MagicalAttackMp (Mana Burn): burns target MP, not HP.</summary>
    string? TrySkillUseManaBurn(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        ZoneEntity? primary = null;
        int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        if (IsMultiHostileTarget(template))
        {
            if (targetId > 0 && _byId.TryGetValue(targetId, out var selected) &&
                IsAttackable(player, selected))
                primary = selected;
        }
        else
        {
            if (targetId <= 0)
                return SkillProtocol.Target;
            if (!_byId.TryGetValue(targetId, out var target))
                return SkillProtocol.Target;
            if (!IsAttackable(player, target))
                return SkillProtocol.Target;
            if (!request.CtrlPressed && NeedsForce(player, target))
                return null;
            if (HostilePlayableRefused(session, player, target, badSkill: true) ||
                SiegeFriendRefused(session, player, target) ||
                PeacePlayableRefused(session, player, target))
                return null;
            if (!VisibleTo(player.ObjectId, targetId))
                return SkillProtocol.Target;
            if (!TryEnsureHostileSkillRange(session, player, target, request, template, now, out var rangeError))
                return rangeError;
            primary = target;
        }

        if (primary != null)
            UpdatePvPStatus(player, primary, now);

        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        var anim = primary ?? player;
        var cast = BuildCast(player, anim, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, anim, now);
        FanoutSkill(player, anim, cast, targetStatus: null, casterStatus);
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        if (primary != null)
            SetPlayerCombatTarget(session, player, primary);
        var victims = IsMultiHostileTarget(template)
            ? HostileAffectTargets(player, primary, template, level).ToList()
            : [primary!];
        ScheduleEffect(player, anim, template, level, now, hitMs, (_, at) =>
        {
            foreach (var t in victims)
            {
                if (t.Dead || t.CurMp <= 0)
                    continue;
                if (t.Kind == ZoneEntityKind.Player &&
                    (SiegeFriendRefused(session, player, t) ||
                     PeacePlayableRefused(session, player, t, notify: false)))
                    continue;
                FlagHostileSkillPvP(player, t, at);
                var drainTarget = ResolveContinuousReflectVictim(
                    player, t, template, Rng(_combatRandom, player), out ZoneCombat.AcisSkillReflect _);
                if (drainTarget.Dead || drainTarget.CurMp <= 0)
                    continue;
                if (BlocksIncomingPlayableHarm(drainTarget))
                    continue;
                ApplyMagicalAttackMpDrain(player, drainTarget, template, level);
            }
        });
        return null;
    }

    /// <summary>Mobius calcCancelEffects / calcCancelStealEffects for buff/debuff categories on a live target.</summary>
    int ApplyDispelByCategoryForSkill(ZoneEntity caster, ZoneEntity target, int skillId, int cancelMagicLevel)
    {
        if (!_skillEffects.TryDispelByCategoryRows(skillId, out var rows))
            return 0;
        int total = 0;
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Slot) || row.Rate <= 0 || row.Max <= 0)
                continue;
            total += ApplyDispelByCategory(caster, target, row.Slot, row.Rate, row.Max, cancelMagicLevel);
        }
        return total;
    }

    int ApplyDispelByCategory(ZoneEntity caster, ZoneEntity target, string slot, int rate, int max, int cancelMagicLevel)
    {
        bool wantBuff = string.Equals(slot, "buff", StringComparison.OrdinalIgnoreCase);
        bool wantDebuff = string.Equals(slot, "debuff", StringComparison.OrdinalIgnoreCase);
        var rnd = Rng(_combatRandom, caster);
        return ZoneAbnormals.DispelByCategory(
            target.Abnormals,
            entry =>
            {
                var skill = _game.Skills.Require(entry.Id);
                if (!skill.CanBeDispeled)
                    return false;
                if (wantBuff)
                    return !skill.IsDebuff;
                if (wantDebuff)
                    return skill.IsDebuff;
                return false;
            },
            entry =>
            {
                // Mobius debuff dispel (Cleanse): rate roll only. Buff cancel uses calcCancelSuccess.
                if (wantDebuff)
                    return rnd.Next(100) < Math.Clamp(rate, 0, 100);
                var skill = _game.Skills.Require(entry.Id);
                int buffMl = skill.TryLevelData(Math.Max(1, entry.SkillLevel), out var ld) ? ld.MagicLevel : 0;
                return ZoneCombat.RollCancelSuccess(rnd, rate, cancelMagicLevel, buffMl);
            },
            max);
    }

    /// <summary>Mobius SystemMessageId 144 THAT_IS_AN_INCORRECT_TARGET.</summary>
    public const int SysMsgIncorrectTarget = 144;

    /// <summary>
    /// Friendly targeting for support skills.
    /// SELF → caster. Explicit living player → that player. A pet / servitor → that summon (a
    /// <c>Summon</c> is <c>Playable</c>, so Mobius never asks for forceUse on it). An attackable NPC that is not a
    /// <c>Monster</c> (Guard, Defender, FriendlyMob) → that creature. A real monster → only with Ctrl (forceUse).
    /// Without Ctrl a monster selection is invalid (no silent self-redirect). Empty selection → caster.
    /// </summary>
    int ResolveFriendlyTargetId(ZoneSession session, ZoneEntity player, SkillUseIntent request, SkillDefinition template)
    {
        if (string.Equals(template.TargetType, "SELF", StringComparison.OrdinalIgnoreCase))
            return player.ObjectId;

        if (SkillDefinition.IsPartyMemberTarget(template.TargetType))
        {
            int partyMemberId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
            if (partyMemberId <= 0)
                return player.ObjectId;
            if (!_byId.TryGetValue(partyMemberId, out var partyMember))
                return 0;
            return IsPartyMemberSkillTarget(player, partyMember) ? partyMemberId : 0;
        }

        int requested = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        if (requested <= 0)
            return player.ObjectId;

        if (!_byId.TryGetValue(requested, out var candidate) || candidate.Dead)
            return 0;

        if (candidate.Kind == ZoneEntityKind.Player || !RequiresForceForSupport(candidate))
            return requested;

        // Mobius checkUseMagicConditions: `effectPoint > 0 && target.isMonster() && !forceUse` → refuse.
        return request.CtrlPressed ? requested : 0;
    }

    /// <summary>
    /// Mobius <c>Skill.getEffectPoint() &gt; 0 &amp;&amp; target.isMonster() &amp;&amp; !forceUse</c>. <c>isMonster()</c>
    /// is true only for the <c>Monster</c> subtree: a <c>Summon</c> (pet / servitor) is <c>Playable</c> and an
    /// <c>Attackable</c> that is not a <c>Monster</c> (Guard, Defender, FriendlyMob) both answer false, so
    /// positive skills need no Ctrl on them.
    /// </summary>
    static bool RequiresForceForSupport(ZoneEntity target) =>
        target.Kind == ZoneEntityKind.Npc && target.Summon == null && IsMonsterEntity(target);

    /// <summary>
    /// Mobius <c>WorldObject.isMonster()</c> for a zone entity. A hand-built spawn without a template type falls
    /// back to the XML attackable flag, which keeps the old forceUse requirement instead of widening it.
    /// </summary>
    static bool IsMonsterEntity(ZoneEntity target) =>
        string.IsNullOrEmpty(target.NpcType)
            ? target.Attackable
            : ZoneCombat.IsMonsterNpcType(target.NpcType);

    /// <summary>
    /// Mobius <c>Attackable.isAttackable()</c>: monsters and the typed attackable NPCs. A summon keeps
    /// <c>isAttackable() == false</c> because it is a <c>Playable</c>.
    /// </summary>
    static bool IsAttackableEntity(ZoneEntity target) =>
        target.Kind == ZoneEntityKind.Npc && target.Summon == null &&
        (string.IsNullOrEmpty(target.NpcType)
            ? target.Attackable
            : ZoneCombat.IsAttackableNpcType(target.NpcType));

    /// <summary>Living player always; a living pet / servitor or non-monster NPC always; a living monster only
    /// when Ctrl forced the support cast.</summary>
    static bool IsFriendlySkillTarget(ZoneEntity caster, ZoneEntity target, bool ctrlPressed)
    {
        if (ReferenceEquals(caster, target))
            return true;
        return target.Kind switch
        {
            ZoneEntityKind.Player => true,
            ZoneEntityKind.Npc => !RequiresForceForSupport(target) || ctrlPressed,
            _ => false
        };
    }

    /// <summary>
    /// Mobius <c>Creature.callSkill</c> for a positive skill: helping a flagged or karma player, or casting on an
    /// <c>isAttackable()</c> creature (a monster, or an attackable NPC such as a Guard), runs
    /// <c>updatePvPStatus()</c> (normal flag time, not in PVP zones). A summon is a <c>Playable</c>, never
    /// <c>isAttackable()</c>, so buffing / healing a pet or servitor never flags — the owner's or anyone else's.
    /// Healing or buffing a white player never flags either.
    /// </summary>
    void FlagForcedSupport(ZoneEntity caster, ZoneEntity target, bool ctrlPressed, long now)
    {
        if (caster.Kind != ZoneEntityKind.Player || ReferenceEquals(caster, target) || InPvpArea(caster))
            return;
        bool flags = target.Kind switch
        {
            ZoneEntityKind.Player => target.PvpFlagged || target.Karma > 0,
            ZoneEntityKind.Npc => IsAttackableEntity(target),
            _ => false
        };
        if (flags)
            RaisePvpFlag(caster, now, PvpNormalTimeMs);
    }

    void IncorrectTarget(ZoneSession session) =>
        ShotNotice(session, SysMsgIncorrectTarget, "That is an incorrect target.");

    /// <summary>
    /// Mobius <c>Skill.isBad()</c>: <c>effectPoint &lt; 0 &amp;&amp; targetType != SELF</c>. Only a "bad" cast puts the caster
    /// into the attack stance — <c>Creature.onMagicFinalizer</c> runs <c>clientStartAutoAttack()</c> under exactly this
    /// condition, and <c>AttackStanceTaskManager</c> then holds <c>atkwait</c> for 15 s.
    /// <para>
    /// A self/party buff is not bad: Dash (4) carries <c>effectPoint +204/+438</c> with <c>targetType SELF</c>, Heal
    /// (1011) and the cleanses are positive as well. Writing <c>CombatUntilUnixMs</c> for those raised the weapon
    /// stance after a Dash, and the same window blocks summon / private store / clan actions for 15 s.
    /// </para>
    /// </summary>
    static bool IsBadSkillForStance(SkillDefinition template, int level) =>
        template.EffectPointAt(level) < 0 &&
        !string.Equals(template.TargetType, "SELF", StringComparison.OrdinalIgnoreCase);

    /// <summary>Stance after a cast: Mobius <c>onMagicFinalizer</c> keeps the 15 s attack stance only for an <see
    /// cref="IsBadSkillForStance">offensive</see> skill. Anything else leaves whatever window was already running.</summary>
    void EnterCombatStanceOnCast(ZoneEntity player, SkillDefinition template, int level, long now)
    {
        if (IsBadSkillForStance(template, level))
            RefreshSharedOwnerCombatStance(player, now);
    }

    /// <summary>
    /// A real player skill cast's timing (aCis <c>beginCast</c> via <see cref="ZoneCombat.AcisSkillCastTimesFromTemplate"/>).
    /// The ONE place a player template's cast times are computed; a rank without coolTimeMs throws naming skill and level.
    /// </summary>
    ZoneCombat.SkillCastTimes CastTimesOf(ZoneEntity player, SkillDefinition template, int level)
    {
        var ps = PlayerStats(player);
        bool spiritAtStart = template.MagicType == 1 &&
                             ZoneCombat.ShotCastRules.SpiritshotCastSpeedAtStart(player.SpiritshotCharge);
        return ZoneCombat.AcisSkillCastTimesFromTemplate(
            template,
            level,
            ps.MAtkSpd,
            ps.PAtkSpd,
            spiritAtStart,
            ZoneCombat.ShotCastRules.EffectWhileCasting(template, SignetSkillIds));
    }

    /// <summary>Mobius calcAtkSpd for skill HitTime + CoolTime (<see cref="CastTimesOf"/>) and ReuseDelay.</summary>
    (int HitMs, int ReuseMs, int CastMs) ScaledSkillTimes(ZoneEntity player, SkillDefinition template, int level = 1)
    {
        var times = CastTimesOf(player, template, level);
        return (times.HitMs, SkillReuseMsFor(player, template, template.ReuseDelayMsAt(level)), times.CastMs);
    }

    static MagicSkillUseMsg BuildCast(
        ZoneEntity caster,
        ZoneEntity target,
        int skillId,
        int level,
        int hitTimeMs,
        int castTimeMs,
        int reuseDelayMs) => new()
        {
            CasterObjectId = caster.ObjectId,
            CasterPos = caster.ToWorldPoint(),
            TargetObjectId = target.ObjectId,
            TargetPos = target.ToWorldPoint(),
            SkillId = skillId,
            SkillLevel = level,
            HitTimeMs = hitTimeMs,
            CastTimeMs = castTimeMs,
            ReuseDelayMs = reuseDelayMs
        };

    static StatusUpdateMsg CasterMpStatus(ZoneEntity player) => new()
    {
        ObjectId = player.ObjectId,
        WireGeneration = RequireWireGeneration(player),
        AttributeIds = [InterludeStatus.CurMp, InterludeStatus.MaxMp],
        Values = [player.CurMp, player.MaxMp]
    };

    void FanoutSkill(
        ZoneEntity caster,
        ZoneEntity target,
        MagicSkillUseMsg cast,
        StatusUpdateMsg? targetStatus,
        StatusUpdateMsg? casterMp)
    {
        var netWatchers = ActorAudience(caster, target);
        if (netWatchers is { Count: > 0 } && NetBridge != null)
        {
            NetBridge.FanoutMagicSkillUse(netWatchers, cast);
            if (targetStatus != null)
            {
                NetBridge.FanoutStatusUpdate(netWatchers, targetStatus);
            }

            if (casterMp != null)
                NetBridge.FanoutStatusUpdate([caster.ObjectId], casterMp);
        }
    }
}

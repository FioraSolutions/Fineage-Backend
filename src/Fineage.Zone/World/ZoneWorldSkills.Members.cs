using Fineage.Game.Quests;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    public const int SysMsgUnsuitableTerms = 113;

    string? TrySkillUseAttack(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        if (!TryResolveHostileSkillTarget(session, player, request, template, now, out var target, out var error))
            return error;
        if (target != null && !IsNpcCorpse(target, now))
        {
            if (!request.CtrlPressed && NeedsForce(player, target))
                return null;
            if (HostilePlayableRefused(session, player, target, badSkill: true) ||
                SiegeFriendRefused(session, player, target) ||
                PeacePlayableRefused(session, player, target))
                return null;
            if (!VisibleTo(player.ObjectId, target.ObjectId))
                return SkillProtocol.Target;
            // Mobius Creature.doCast / Skill.checkCondition: target out of sight → SysMsg 181, no cast.
            if (!CanSeeTarget(player, target))
            {
                CannotSeeTarget(session);
                return null;
            }
        }
        else if (target != null && !VisibleTo(player.ObjectId, target.ObjectId))
            return SkillProtocol.Target;

        player.Intent.AutoAttackTargetId = 0;
        if (_skillCombat.TryGet(request.SkillId, out var combat))
            return CastMobiusAttack(session, player, target, request.SkillId, level, combat, template, levelData, now);

        // Fail-loud: attack skills without skill-combat.json rows must not invent damage (was power+10 stub).
        ZoneHotPathLogs.SkillCombatMissing(request.SkillId);
        return SkillProtocol.NoCombat;
    }

    string? TrySkillUseBuff(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        if (SkillDefinition.IsPartyAffectTarget(template.TargetType))
        {
            var targets = CollectPartyAffectTargets(player, template, level);
            if (targets.Count == 0 || player.Dead || player.CurHp <= 0)
            {
                IncorrectTarget(session);
                return null;
            }

            return ExecuteFriendlyBuffCast(session, player, request, template, levelData, level, now, targets,
                animTarget: player);
        }

        int targetId = ResolveFriendlyTargetId(session, player, request, template);
        if (targetId <= 0)
        {
            IncorrectTarget(session);
            return null;
        }
        if (!_byId.TryGetValue(targetId, out var target))
        {
            IncorrectTarget(session);
            return null;
        }
        if (!IsFriendlySkillTarget(player, target, request.CtrlPressed) || target.Dead || target.CurHp <= 0)
        {
            IncorrectTarget(session);
            return null;
        }
        if (targetId != player.ObjectId && !VisibleTo(player.ObjectId, targetId))
        {
            IncorrectTarget(session);
            return null;
        }
        if (!InSkillCastRange(player, target, template.CastRange))
            return SkillProtocol.Range;

        return ExecuteFriendlyBuffCast(session, player, request, template, levelData, level, now, [target],
            animTarget: target);
    }

    string? ExecuteFriendlyBuffCast(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now,
        IReadOnlyList<ZoneEntity> targets,
        ZoneEntity animTarget)
    {
        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        FlagForcedSupport(player, animTarget, request.CtrlPressed, now);
        var cast = BuildCast(player, animTarget, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, animTarget, now);
        FanoutSkill(player, animTarget, cast, targetStatus: null, casterStatus);
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        var targetIds = targets.Select(static t => t.ObjectId).ToArray();
        ScheduleEffect(player, animTarget, template, level, now, hitMs, (_, at) =>
        {
            foreach (int objectId in targetIds)
            {
                if (!_byId.TryGetValue(objectId, out var t) || t.Dead || t.CurHp <= 0)
                    continue;
                FlagForcedSupport(player, t, request.CtrlPressed, at);
                if (t.Kind == ZoneEntityKind.Npc && ApplyOwnedSkillSee(player, t))
                    continue;
                ApplyElementSeedsFromSkill(template, t, at);
                if (!TryIncreaseSeedEffect(t, template, levelData, at))
                    ApplyAbnormalFromSkill(template, levelData, t, at, attacker: player);
                if (t.Kind == ZoneEntityKind.Player)
                    RefreshPlayerMaxima(t, fanout: false);
                ApplyAcisPercentRecoveryAfterBuff(player, t, template, levelData);
                if (ReferenceEquals(t, player))
                    ApplyFocusEnergyAfterCombatHit(player, request.SkillId, level);
                if (player.Kind == ZoneEntityKind.Player)
                    ApplyAcisAttackableSkillSeeAggro(player, [t], template, level);
            }
        });
        return null;
    }


    /// <summary>
    /// Mobius <c>isInsideRadius2D(target, castRange + both collision radii)</c>. Used for friendly skills
    /// that simply refuse when the target is too far (no moveToPawn).
    /// </summary>
    bool InSkillCastRange(ZoneEntity caster, ZoneEntity target, int castRange) =>
        ZoneCombat.Within(caster.X, caster.Y, target.X, target.Y, SkillCastReach(castRange, caster, target));

    /// <summary>
    /// Mobius <c>AI_INTENTION_CAST</c>: if the target is outside <see cref="SkillCastReach"/>, walk in
    /// (<c>maybeMoveToPawn(target, castRange)</c>) and queue the cast on arrival. The +100 in Mobius is only
    /// follow hysteresis, not extra start range.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the caster is already in range and the skill may start.
    /// <see langword="false"/> when an approach was started (<paramref name="error"/> is null) or the target
    /// cannot be reached (<paramref name="error"/> is <see cref="SkillProtocol.Range"/>).
    /// </returns>
    bool TryEnsureHostileSkillRange(
        ZoneSession session,
        ZoneEntity player,
        ZoneEntity target,
        SkillUseIntent request,
        Fineage.Game.Skills.SkillDefinition template,
        long now,
        out string? error)
    {
        error = null;
        int reach = SkillCastReach(template.CastRange, player, target);
        if (ZoneCombat.Within(player.X, player.Y, target.X, target.Y, reach))
            return true;
        long travelMs = ApproachTarget(player, target, reach);
        if (travelMs < 0)
        {
            error = SkillProtocol.Range;
            return false;
        }
        player.Intent.AutoAttackTargetId = 0;
        player.Intent.PendingTalkNpcId = 0;
        player.Intent.PendingTalkAtUnixMs = 0;
        SetPlayerCombatTarget(session, player, target);
        player.Intent.PendingCastSkillId = request.SkillId;
        player.Intent.PendingCastTargetId = target.ObjectId;
        player.Intent.PendingCastAtUnixMs = now + travelMs;
        player.Intent.PendingCastTargetWireGeneration = 0;
        return false;
    }

    /// <summary>Instant heal/utility (Elemental Heal, Heal, Self Heal, …).</summary>
}

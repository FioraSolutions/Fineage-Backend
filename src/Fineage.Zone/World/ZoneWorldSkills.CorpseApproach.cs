using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis / Mobius corpse-target skills with a single selected corpse: validate before walk, moveToPawn when out of
/// <see cref="SkillCastReach"/>, re-validate on arrival (decay, respawn wire generation, sweep rights).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis <c>DecayTaskManager.isCorpseActionAllowed</c> for <c>L2SkillType.DRAIN</c> on <c>TARGET_CORPSE_MOB</c> (~1861).</summary>
    bool MobCorpseDrainWindowOpen(ZoneEntity npc, long now)
    {
        if (npc.DecayAtMs <= now)
            return false;
        bool spoiled = npc.SpoilerObjectId != 0 || npc.Seeded;
        long totalMs = _spoilRules.CorpseMs(spoiled);
        long remaining = npc.DecayAtMs - now;
        return remaining > totalMs / 2;
    }

    bool IsNpcCorpse(ZoneEntity target, long now) =>
        target.Kind == ZoneEntityKind.Npc
        && target.CurHp <= 0
        && target.DecayAtMs > now;

    /// <summary>Returns false when the target is not the same corpse instance (respawn / revived mob).</summary>
    bool CorpseIdentityStillValid(ZoneEntity target, uint expectedWireGeneration)
    {
        if (expectedWireGeneration == 0)
            return true;
        return RequireWireGeneration(target) == expectedWireGeneration;
    }

    /// <summary>Refuse pre-walk: living mob, vanished corpse, or failed sweep/drain gates.</summary>
    bool TryValidateMobCorpseForSkill(
        ZoneSession session,
        ZoneEntity player,
        ZoneEntity target,
        SkillDefinition template,
        int skillId,
        bool sweep,
        bool requireDrainWindow,
        uint expectedWireGeneration,
        out string? error)
    {
        error = null;
        if (!VisibleTo(player.ObjectId, target.ObjectId))
        {
            error = SkillProtocol.Target;
            return false;
        }
        if (!CorpseIdentityStillValid(target, expectedWireGeneration))
        {
            IncorrectTarget(session);
            return false;
        }
        long now = NowUnixMs();
        if (!IsNpcCorpse(target, now))
        {
            if (sweep)
                Notice(session, _spoilRules.Messages.InvalidTarget, "Invalid target.");
            else
                IncorrectTarget(session);
            error = SkillProtocol.Target;
            return false;
        }
        if (requireDrainWindow && !MobCorpseDrainWindowOpen(target, now))
        {
            SelfLine(session, _spoilRules.Messages.CorpseTooOld, "The corpse is too old. The skill cannot be used.");
            return false;
        }
        if (sweep)
        {
            if (!TryNotifySweepRefusal(session, player, target))
                return false;
            return true;
        }
        if (!target.Attackable && skillId != 0)
        {
            IncorrectTarget(session);
            return false;
        }
        return true;
    }

    bool TryValidatePlayableCorpseForResurrection(
        ZoneSession session,
        ZoneEntity target,
        uint expectedWireGeneration,
        out string? error)
    {
        error = null;
        if (!target.Dead)
        {
            IncorrectTarget(session);
            return false;
        }
        if (!CorpseIdentityStillValid(target, expectedWireGeneration))
        {
            IncorrectTarget(session);
            return false;
        }
        if (!VisibleTo(session.ObjectId, target.ObjectId))
        {
            IncorrectTarget(session);
            return false;
        }
        return true;
    }

    /// <summary>
    /// Mobius <c>AI_INTENTION_CAST</c> after <c>maybeMoveToPawn</c>: queue <see cref="PlayerIntent.PendingCastSkillId"/>
    /// when outside <see cref="SkillCastReach"/>.
    /// </summary>
    /// <returns><see langword="true"/> when in range and the caller may pay MP and start the cast.</returns>
    bool TryNotifySweepRefusal(ZoneSession session, ZoneEntity player, ZoneEntity target)
    {
        long now = NowUnixMs();
        bool corpse = target.Kind == ZoneEntityKind.Npc && target.Attackable && target.CurHp <= 0 && target.DecayAtMs > 0;
        var refusal = _spoilRules.Sweep(corpse, target.SpoilerObjectId, player.ObjectId,
            SameParty(player.ObjectId, target.SpoilerObjectId), target.DecayAtMs - now);
        if (refusal == SweepRefusal.None && !CanReceiveSweep(player, target.SweepItems))
        {
            if (!CanReceiveAnySweepWeight(player, target.SweepItems))
                Notice(session, NpcServiceProtocol.WeightLimit, NpcServiceProtocol.WeightLimitText);
            else
                Notice(session, NpcServiceProtocol.InventoryFull, NpcServiceProtocol.InventoryFullText);
            return false;
        }
        var msg = _spoilRules.Messages;
        switch (refusal)
        {
            case SweepRefusal.None:
                return true;
            case SweepRefusal.InvalidTarget:
                Notice(session, msg.InvalidTarget, "Invalid target.");
                return false;
            case SweepRefusal.NotSpoiled:
                Notice(session, msg.SweepNotSpoiled, "Sweeper failed, target not spoiled.");
                return false;
            case SweepRefusal.NoRights:
                Notice(session, msg.NoSweepRights, "There are no priority rights on a sweeper.");
                return false;
            case SweepRefusal.CorpseTooOld:
                Notice(session, msg.CorpseTooOld, "The corpse is too old. The skill cannot be used.");
                return false;
            default:
                return false;
        }
    }

    bool TryEnsureSingleCorpseCastRange(
        ZoneSession session,
        ZoneEntity player,
        ZoneEntity target,
        SkillUseIntent request,
        SkillDefinition template,
        long now,
        out string? error)
    {
        error = null;
        if (!SkillDefinition.IsSingleCorpseApproachTarget(template.TargetType))
        {
            if (template.CastRange > 0 && !InSkillCastRange(player, target, template.CastRange))
            {
                error = SkillProtocol.Range;
                return false;
            }
            return true;
        }

        int reach = SkillCastReach(template.CastRange, player, target);
        if (ZoneCombat.Within(player.X, player.Y, target.X, target.Y, reach))
            return true;
        long travelMs = ApproachTarget(player, target, reach);
        if (travelMs < 0)
        {
            if (ZoneCombat.Within(player.X, player.Y, target.X, target.Y, reach))
                return true;
            error = SkillProtocol.Range;
            return false;
        }
        player.Intent.AutoAttackTargetId = 0;
        player.Intent.PendingTalkNpcId = 0;
        player.Intent.PendingTalkAtUnixMs = 0;
        SetPlayerCombatTarget(session, player, target);
        player.Intent.PendingCastSkillId = request.SkillId;
        player.Intent.PendingCastTargetId = target.ObjectId;
        player.Intent.PendingCastCtrlPressed = request.CtrlPressed;
        player.Intent.PendingCastTargetWireGeneration = RequireWireGeneration(target);
        player.Intent.PendingCastAtUnixMs = now + travelMs;
        return false;
    }

    void ClearPendingCastIntent(PlayerIntent intent)
    {
        intent.PendingCastSkillId = 0;
        intent.PendingCastTargetId = 0;
        intent.PendingCastCtrlPressed = false;
        intent.PendingCastAtUnixMs = 0;
        intent.PendingCastTargetWireGeneration = 0;
    }

    /// <summary>
    /// aCis <c>TARGET_AREA_CORPSE_MOB</c>: selected dead <c>Attackable</c> primary, not <see cref="ZoneWorldCombat.IsAttackable"/>.
    /// </summary>
    bool TryResolveAreaCorpseMobHostileTarget(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        long now,
        out ZoneEntity? target,
        out string? error,
        bool sweepGates = false)
    {
        target = null;
        error = null;
        int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        if (targetId <= 0 || !_byId.TryGetValue(targetId, out var corpse))
        {
            error = SkillProtocol.Target;
            return false;
        }
        if (!TryValidateMobCorpseForSkill(session, player, corpse, template, request.SkillId, sweep: sweepGates,
                requireDrainWindow: false, request.PendingTargetWireGeneration, out error))
            return false;
        if (!TryEnsureSingleCorpseCastRange(session, player, corpse, request, template, now, out error))
            return false;
        target = corpse;
        return true;
    }

    /// <summary>aCis <c>L2Character.callSkill</c> <c>endDecayTask</c> after CORPSE_MOB / AREA_CORPSE_MOB.</summary>
    void TryConsumeBodyForSkill(int skillId, ZoneEntity npc)
    {
        if (npc.Kind != ZoneEntityKind.Npc || !_skillEffects.TryGet(skillId, out var rows))
            return;
        foreach (var effect in rows)
        {
            if (effect.Name.Equals("ConsumeBody", StringComparison.OrdinalIgnoreCase))
            {
                DespawnNpc(npc);
                return;
            }
        }
    }
}
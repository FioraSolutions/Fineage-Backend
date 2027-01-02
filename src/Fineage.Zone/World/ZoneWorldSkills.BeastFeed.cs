using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>aCis <c>BEAST_FEED</c> skills Golden Spice (2188) / Crystal Spice (2189).</summary>
public sealed partial class ZoneWorld
{
    string? TrySkillUseBeastFeed(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
        {
            IncorrectTarget(session);
            return null;
        }

        if (target.Kind != ZoneEntityKind.Npc || target.Dead || target.CurHp <= 0 ||
            !FeedableBeasts.IsFeedableBeast(target.NpcId))
        {
            IncorrectTarget(session);
            return null;
        }

        if (player.Dead)
            return SkillProtocol.Dead;
        if (!VisibleTo(player.ObjectId, targetId))
        {
            IncorrectTarget(session);
            return null;
        }

        if (!ZoneCombat.InCastRange(player.X, player.Y, target.X, target.Y, Math.Max(40, template.CastRange)))
        {
            int reach = Math.Max(40, template.CastRange);
            long travelMs = ApproachTarget(player, target, reach);
            if (travelMs < 0)
                return SkillProtocol.Range;
            player.Intent.AutoAttackTargetId = 0;
            SetPlayerCombatTarget(session, player, target);
            player.Intent.PendingCastSkillId = request.SkillId;
            player.Intent.PendingCastTargetId = targetId;
            player.Intent.PendingCastAtUnixMs = now + travelMs;
            return null;
        }

        if (!CanSeeTarget(player, target))
        {
            CannotSeeTarget(session);
            return null;
        }

        if (ConsumeItemBlocked(session, player, levelData))
            return null;

        player.Intent.AutoAttackTargetId = 0;
        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus);
        player.CastingUntilMs = now + Math.Max(0, castMs);

        ScheduleEffect(player, target, template, level, now, hitMs, (_, at) =>
        {
            if (target.Dead || target.CurHp <= 0)
                return;
            TryFeedableBeastsOnSkillSee(player, target, request.SkillId, at);
        });
        return null;
    }
}
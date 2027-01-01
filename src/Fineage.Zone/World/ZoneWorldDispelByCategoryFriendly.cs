using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius <c>DispelByCategory</c> with <c>slot=debuff</c> (Cleanse 1409): friendly ONE-target cleanse that strips
/// dispellable debuffs via <c>calcCancelEffects</c>, not the hostile Cancellation path.
/// </summary>
public sealed partial class ZoneWorld
{
    string? TrySkillUseDispelByCategoryFriendly(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now,
        SkillEffectCatalog.Effect dispel)
    {
        int targetId = ResolveCleanseTargetId(session, player, request, template);
        if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
        {
            IncorrectTarget(session);
            return null;
        }
        if (target.Dead)
        {
            IncorrectTarget(session);
            return null;
        }
        if (!IsFriendlySkillTarget(player, target, request.CtrlPressed))
        {
            IncorrectTarget(session);
            return null;
        }
        if (targetId != player.ObjectId && !VisibleTo(player.ObjectId, targetId))
        {
            IncorrectTarget(session);
            return null;
        }
        if (template.CastRange > 0 &&
            targetId != player.ObjectId &&
            !InSkillCastRange(player, target, template.CastRange))
            return SkillProtocol.Range;

        if (string.IsNullOrWhiteSpace(dispel.Slot))
            throw new InvalidOperationException($"skill {request.SkillId} DispelByCategory missing slot");
        if (dispel.Rate <= 0)
            throw new InvalidOperationException($"skill {request.SkillId} DispelByCategory missing rate");
        if (dispel.Max <= 0)
            throw new InvalidOperationException($"skill {request.SkillId} DispelByCategory missing max");

        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        FlagForcedSupport(player, target, request.CtrlPressed, now);
        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus);
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        session.SelectedTargetId = targetId;

        int cancelMl = Math.Max(1, levelData.MagicLevel);
        int skillId = request.SkillId;
        ScheduleEffect(player, target, template, level, now, hitMs, (t, _) =>
        {
            int removed = ApplyDispelByCategoryForSkill(player, t, skillId, cancelMl, level);
            if (removed <= 0)
                return;
            RefreshRunSpeed(t);
            FanoutAbnormal(t);
        });
        return null;
    }
}
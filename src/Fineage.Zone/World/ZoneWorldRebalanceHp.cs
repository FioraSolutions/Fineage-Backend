using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

/// <summary>Mobius <c>RebalanceHP</c> instant effect (Balance Life 1335).</summary>
public sealed partial class ZoneWorld
{
    string? TrySkillUseRebalanceHp(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        var target = player;
        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus!);
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);

        int affectRange = ResolveAffectRange(template, level);
        ScheduleEffect(player, target, template, level, now, hitMs, (_, _) =>
            ApplyRebalanceHp(player, template, affectRange));
        return null;
    }

    /// <summary>
    /// Mobius <c>RebalanceHP</c>: sum living party members' (and their living summons') HP within
    /// <paramref name="affectRange"/> of the caster, compute shared %, set each bar to
    /// <c>maxHp × percent</c> (heals respect <c>CurHp</c> when already above recoverable — we clamp to max).
    /// </summary>
    internal void ApplyRebalanceHp(ZoneEntity caster, SkillDefinition template, int affectRange)
    {
        if (_party.Of(caster.ObjectId) is null)
            return;

        var victims = new List<ZoneEntity>();
        foreach (var member in PartyMembersOf(caster))
        {
            if (member.InstanceId != caster.InstanceId)
                continue;
            if (!member.Dead && InRebalanceRange(caster, member, affectRange))
                victims.Add(member);
            var summon = SummonOf(member);
            if (summon != null && !summon.Dead && InRebalanceRange(caster, summon, affectRange))
                victims.Add(summon);
        }

        if (victims.Count == 0)
            return;

        double fullHp = 0, currentHp = 0;
        foreach (var v in victims)
        {
            fullHp += v.MaxHp;
            currentHp += v.CurHp;
        }
        if (fullHp <= 0)
            return;

        double percent = currentHp / fullHp;
        foreach (var v in victims)
        {
            int before = v.CurHp;
            int next = RebalanceHpForEntity(v, percent);
            if (next == before)
                continue;
            v.CurHp = next;
            FanoutVitals(v, v.Kind == ZoneEntityKind.Player ? PlayerVitalsStatus(v) : StatusFor(v));
        }
    }

    static bool InRebalanceRange(ZoneEntity caster, ZoneEntity entity, int affectRange) =>
        ZoneCombat.InCastRange(caster.X, caster.Y, entity.X, entity.Y, affectRange);

    /// <summary>Mobius: when raising HP, do not push above current if already overhealed; cap at max.</summary>
    internal static int RebalanceHpForEntity(ZoneEntity entity, double percentHp)
    {
        double newHp = entity.MaxHp * percentHp;
        if (newHp > entity.CurHp)
            newHp = Math.Min(newHp, entity.MaxHp);
        int clamped = (int)Math.Floor(newHp);
        if (clamped < 1)
            clamped = 1;
        if (clamped > entity.MaxHp)
            clamped = entity.MaxHp;
        return clamped;
    }
}
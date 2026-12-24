using Fineage.Game.Skills;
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

        FlagForcedSupport(player, player, request.CtrlPressed, now);
        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus!);
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);

        int affectRange = ResolveAffectRange(template, level);
        ScheduleEffect(player, target, template, level, now, hitMs, (_, at) =>
            ApplyRebalanceHp(player, affectRange, at));
        return null;
    }

    /// <summary>
    /// Mobius <c>RebalanceHP</c>: sum living party members' (and their living summons') HP within
    /// <paramref name="affectRange"/> of the caster (3D), compute shared %, set each bar proportionally.
    /// </summary>
    internal void ApplyRebalanceHp(ZoneEntity caster, int affectRange, long nowUnixMs)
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

        long fullHp = 0, currentHp = 0;
        foreach (var v in victims)
        {
            fullHp += v.MaxHp;
            currentHp += v.CurHp;
        }
        if (fullHp <= 0)
            return;

        foreach (var v in victims)
        {
            int before = v.CurHp;
            int next = RebalanceHpFromPool(v.MaxHp, currentHp, fullHp);
            if (next == before)
                continue;
            v.CurHp = next; // hp-write: Mobius RebalanceHP pool set (proportional %), not incoming damage
            if (v.Kind == ZoneEntityKind.Player)
                FlagForcedSupport(caster, v, ctrlPressed: false, nowUnixMs);
            FanoutVitals(v, v.Kind == ZoneEntityKind.Player ? PlayerVitalsStatus(v) : StatusFor(v));
        }
    }

    static bool InRebalanceRange(ZoneEntity caster, ZoneEntity entity, int affectRange) =>
        ZoneCombat.InAffectRange3D(caster.X, caster.Y, caster.Z, entity.X, entity.Y, entity.Z, affectRange);

    /// <summary>Mobius integer pool: <c>maxHp * sumCur / sumMax</c>, clamped to [1, maxHp].</summary>
    internal static int RebalanceHpFromPool(int maxHp, long sumCurHp, long sumMaxHp)
    {
        if (sumMaxHp <= 0 || maxHp <= 0)
            return Math.Max(1, maxHp > 0 ? 1 : 0);
        int next = (int)(maxHp * sumCurHp / sumMaxHp);
        if (next < 1)
            next = 1;
        if (next > maxHp)
            next = maxHp;
        return next;
    }
}
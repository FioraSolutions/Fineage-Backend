using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis <c>MinionList.onAssist</c> and <c>L2Attackable.reduceCurrentHp</c> master/minion assist chain
/// (<c>ref/acis-382-stable/java/MinionList.java</c>).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis <c>L2MonsterInstance.isRaid()</c> / <c>MinionList.onAssist</c> raid aggro multiplier.</summary>
    static bool AcisMinionMasterIsRaid(ZoneEntity master) =>
        master.Kind == ZoneEntityKind.Npc &&
        master.NpcType is "RaidBoss" or "GrandBoss";

    /// <summary>
    /// Mobius-style combat flag: <c>AggroTargetId &gt; 0</c> mirrors aCis <c>L2Character.isInCombat()</c> for attackables.
    /// </summary>
    static bool AcisAttackableInCombat(ZoneEntity npc) =>
        npc.Kind == ZoneEntityKind.Npc && npc.AggroTargetId > 0;

    /// <summary>
    /// aCis <c>L2Attackable.reduceCurrentHp</c> / <c>L2AttackableAI.onEvtAttacked</c>: when a monster or its master
    /// is damaged, pull privates from <see cref="ZoneEntity.MinionIds"/> with retail hate amounts.
    /// </summary>
    void NotifyAcisMinionAssistOnNpcDamaged(ZoneEntity caller, ZoneEntity attacker)
    {
        if (caller.Kind != ZoneEntityKind.Npc || caller.Summon != null || attacker.CurHp <= 0)
            return;
        if (!ZoneCombat.TakesNpcCombatDamage(caller.NpcType, caller.Attackable))
            return;

        // aCis: damage on the master uses its MinionList; damage on a private uses the leader's MinionList only.
        if (caller.LeaderObjectId > 0 && _byId.TryGetValue(caller.LeaderObjectId, out var master) &&
            master.Kind == ZoneEntityKind.Npc)
            AcisMinionListOnAssist(caller, attacker, master);
        else
            AcisMinionListOnAssist(caller, attacker, caller);
    }

    /// <summary>aCis <c>MinionList.onAssist(caller, attacker)</c>.</summary>
    void AcisMinionListOnAssist(ZoneEntity caller, ZoneEntity attacker, ZoneEntity master)
    {
        if (master.CurHp <= 0 || master.Dead)
            return;
        if (master.MinionIds.Count == 0 && !_minions.TryGet(master.NpcId, out _))
            return;

        if (!master.Dead && !AcisAttackableInCombat(master))
            ApplyMinionAssistHate(master, attacker, hate: 1);

        bool callerIsMaster = caller.ObjectId == master.ObjectId;
        int aggro = callerIsMaster ? 10 : 1;
        if (AcisMinionMasterIsRaid(master))
            aggro *= 10;

        foreach (int minionId in master.MinionIds)
        {
            if (!_byId.TryGetValue(minionId, out var minion) || minion.Dead || minion.CurHp <= 0)
                continue;
            if (!callerIsMaster && AcisAttackableInCombat(minion))
                continue;
            ApplyMinionAssistHate(minion, attacker, aggro);
        }
    }

    /// <summary>
    /// aCis <c>MinionList.onAssist</c> <c>addDamageHate</c> with no distance gate. <see cref="AddHate"/> runs
    /// <see cref="MostHated"/> immediately and drops entries outside <see cref="ZoneCombat.AggroForgetRange"/> from
    /// the minion's position, which would erase assist on a far private; record the hate without that purge.
    /// </summary>
    void ApplyMinionAssistHate(ZoneEntity npc, ZoneEntity attacker, long hate)
    {
        RecordHate(npc, attacker, hate);
        if (npc.AggroTargetId == 0 && ValidHateTarget(npc, attacker.ObjectId))
            SetAggroTarget(npc, attacker.ObjectId);
    }
}
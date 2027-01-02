using Fineage.Game.Services;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

/// <summary>aCis group onAttack hooks: flee, Ol Mahum, minions, polymorph, Splendor (#1734).</summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// aCis scripted onAttack after damage is applied. Returns true when the victim must not build hate (fleeing NPCs).
    /// </summary>
    bool TryAttackableAiScriptOnNpcDamaged(ZoneEntity npc, ZoneEntity attacker, ZoneEntity credit, long now)
    {
        if (npc.Kind != ZoneEntityKind.Npc || npc.NpcId <= 0 || npc.Dead)
            return false;

        if (TryPolymorphingOnAttack(npc, attacker, credit))
            return true;
        if (TrySplendorTransform(npc, attacker, credit))
            return true;

        TrySummonMinionsOnAttack(npc, attacker, credit, now);
        TryOlMahumGeneralOnAttack(npc, credit, now);
        return TryFleeingNpcOnAttack(npc, attacker, now);
    }

    void TrySummonMinionsOnAttack(ZoneEntity leader, ZoneEntity attacker, ZoneEntity credit, long now)
    {
        if (leader.AttackableAiScriptLatched || !AttackableAiScripts.TrySummonMinionWave(leader.NpcId, out var wave))
            return;

        leader.AttackableAiScriptLatched = true;
        if (wave.LeaderShoutLines is { Count: > 0 })
        {
            int pick = Rng(_combatRandom, leader).Next(wave.LeaderShoutLines.Count);
            NpcSay(leader, wave.LeaderShoutLines[pick], credit.Name);
        }

        foreach (int minionId in wave.MinionNpcIds)
        {
            if (SpawnAttackableAiMinion(leader, minionId) is not { } minion)
                continue;
            if (wave.MinionsHateAttacker)
                AddHate(minion, attacker, hate: DamageHate(1, minion.Level));
        }
    }

    ZoneEntity? SpawnAttackableAiMinion(ZoneEntity leader, int minionNpcId)
    {
        var template = NpcCatalog.LoadDefault().Get(minionNpcId);
        var rng = Rng(_spawnRandom, leader);
        double angle = rng.NextDouble() * Math.PI * 2;
        int dist = 40 + rng.Next(0, 41);
        int x = leader.X + (int)(Math.Cos(angle) * dist);
        int y = leader.Y + (int)(Math.Sin(angle) * dist);
        int z = leader.Z;
        if (_geo.HasGeo(x, y))
            z = _geo.GetHeight(x, y, z);

        int objectId = AllocateQuestNpcObjectId();
        var def = SpawnCatalog.FromTemplate(objectId, template, x, y, z, leader.Heading);
        var entity = BuildNpcPawn(def);
        entity.InstanceId = leader.InstanceId;
        entity.HomeSet = true;
        entity.HomeX = x;
        entity.HomeY = y;
        entity.HomeZ = z;
        RegisterNpcPawn(entity);
        FanoutNewNpc(entity);
        return entity;
    }

    void TryOlMahumGeneralOnAttack(ZoneEntity npc, ZoneEntity credit, long now)
    {
        if (!AttackableAiScripts.OlMahumGeneral(npc.NpcId))
            return;

        if (!npc.AttackableAiScriptLatched)
        {
            npc.AttackableAiScriptLatched = true;
            NpcSay(npc, AttackableAiScripts.OlMahumFirstAttackShout, credit.Name);
            return;
        }

        if (npc.MaxHp <= 0)
            return;
        double ratio = (double)npc.CurHp / npc.MaxHp;
        if (ratio > AttackableAiScripts.OlMahumLowHpRatio)
            return;
        if (Rng(_combatRandom, npc).Next(100) >= AttackableAiScripts.OlMahumLowHpShoutChancePercent)
            return;
        var lines = AttackableAiScripts.OlMahumLowHpShouts;
        if (lines.Count == 0)
            return;
        NpcSay(npc, lines[Rng(_combatRandom, npc).Next(lines.Count)], credit.Name);
    }

    /// <summary>aCis <c>FleeingNPCs</c>: victims always flee; Elpy flees 1-in-3; all go IDLE (no hate).</summary>
    bool TryFleeingNpcOnAttack(ZoneEntity npc, ZoneEntity attacker, long now)
    {
        bool victim = AttackableAiScripts.FleeingVictim(npc.NpcId);
        bool elpy = AttackableAiScripts.FleeingElpy(npc.NpcId);
        if (!victim && !elpy)
            return false;

        if (elpy && !victim && Rng(_combatRandom, npc).Next(3) != 2)
        {
            StopNpcFight(npc, now);
            return true;
        }

        int maxOffset = victim ? AttackableAiScripts.FleeVictimMaxOffset : AttackableAiScripts.FleeElpyMaxOffset;
        TryAttackableAiFleeShuffle(npc, attacker, maxOffset, now);
        StopNpcFight(npc, now);
        return true;
    }

    void StopNpcFight(ZoneEntity npc, long now)
    {
        AbortAttack(npc, "attackable-ai-flee");
        SetAggroTarget(npc, 0);
        npc.HateList.Clear();
        npc.Chasing = false;
    }

    /// <summary>aCis random MOVE_TO within ±offset, destination clamped through geodata.</summary>
    void TryAttackableAiFleeShuffle(ZoneEntity npc, ZoneEntity attacker, int maxOffset, long now)
    {
        var rng = Rng(_combatRandom, npc);
        int dx = rng.Next(-maxOffset, maxOffset + 1);
        int dy = rng.Next(-maxOffset, maxOffset + 1);
        if (dx == 0 && dy == 0)
            dx = maxOffset;

        int destX = npc.X + dx;
        int destY = npc.Y + dy;
        int destZ = npc.Z;
        if (_geo.HasGeo(npc.X, npc.Y))
        {
            (destX, destY, destZ) = _geo.MoveCheck(npc.X, npc.Y, npc.Z, destX, destY, destZ, out _, Doors);
            destZ = _geo.GetHeight(destX, destY, destZ);
        }
        else
            destZ = SanitizeDestZ(npc.X, npc.Y, npc.Z, destX, destY, destZ);

        if (!npc.Running)
        {
            npc.Running = true;
            FanoutMoveType(npc);
        }

        npc.Chasing = false;
        StartNpcMove(npc, destX, destY, destZ, now);
    }
}
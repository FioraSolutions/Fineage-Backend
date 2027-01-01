using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

/// <summary>aCis 382 <c>AttackableAI.thinkAttack</c> melee range + chase (not Mobius stop-behind stale target).</summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis 382: combinedCollision + physRange + movement slack; chase offset with moving-target −30.</summary>
    internal readonly record struct MobMeleeThinkRange(int Range, int ChaseOffset);

    internal MobMeleeThinkRange MobMeleeThinkRangeFor(ZoneEntity npc, ZoneEntity target)
    {
        int combined = CollisionRadiusOf(npc) + CollisionRadiusOf(target);
        int range = combined + Math.Max(0, npc.AttackRange);
        if (target.MoveActive)
            range += 15;
        if (npc.MoveActive)
            range += 15;
        int chaseOffset = target.MoveActive ? Math.Max(10, range - 30) : Math.Max(10, range);
        return new(range, chaseOffset);
    }

    static double PlanarDistance(ZoneEntity a, ZoneEntity b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    void PrepareMobChaseRun(ZoneEntity npc, long now)
    {
        if (!npc.HomeSet)
        {
            npc.HomeSet = true;
            (npc.HomeX, npc.HomeY, npc.HomeZ) = (npc.X, npc.Y, npc.Z);
        }

        CancelReturnHome(npc);
        if (!npc.Running)
        {
            npc.Running = true;
            FanoutMoveType(npc);
        }
    }

    /// <summary>Open-field / out-of-reach: retarget live chase offset every tick (no XY deadband).</summary>
    void MobDirectChaseStep(ZoneEntity npc, ZoneEntity target, int chaseOffset, long now)
    {
        now = MoveStampTime(now, npc);
        if (IsTreasureBox(npc.NpcId) || !NpcCanMove(npc))
            return;

        double dx = target.X - npc.X;
        double dy = target.Y - npc.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 1)
            dist = 1;

        int destX = (int)Math.Round(target.X - dx / dist * chaseOffset);
        int destY = (int)Math.Round(target.Y - dy / dist * chaseOffset);
        int destZ = target.Z;

        PrepareMobChaseRun(npc, now);
        npc.Chasing = true;
        npc.ChaseDestX = destX;
        npc.ChaseDestY = destY;

        if (npc.PathfindPending)
        {
            npc.PathfindPending = false;
            DequeueNpcPathfind(npc.ObjectId);
        }

        npc.MovePath.Clear();
        AdvanceMove(npc, now);

        if (_geo.HasGeo(npc.X, npc.Y))
        {
            npc.Z = _geo.GetHeight(npc.X, npc.Y, npc.Z);
            (destX, destY, destZ) = _geo.MoveCheck(npc.X, npc.Y, npc.Z, destX, destY, destZ, out bool blocked, Doors);
            if (blocked)
            {
                MobLosChaseStep(npc, target, now);
                return;
            }
        }
        else
            destZ = SanitizeDestZ(npc.X, npc.Y, npc.Z, destX, destY, destZ);

        npc.MoveDestX = destX;
        npc.MoveDestY = destY;
        npc.MoveDestZ = destZ;
        if (!npc.MoveActive && (npc.X != destX || npc.Y != destY))
        {
            npc.MoveLastTickMs = now;
            SetMoveActive(npc, true);
        }
    }

    /// <summary>In melee range but no LOS: pathfind toward the target; debounce while a search or geo path is active.</summary>
    void MobLosChaseStep(ZoneEntity npc, ZoneEntity target, long now)
    {
        if (IsTreasureBox(npc.NpcId) || !NpcCanMove(npc))
            return;

        PrepareMobChaseRun(npc, now);
        npc.Chasing = true;

        int wantX = target.X, wantY = target.Y, wantZ = target.Z;
        if (npc.PathfindPending)
        {
            npc.PathWantX = wantX;
            npc.PathWantY = wantY;
            npc.PathWantZ = wantZ;
            return;
        }

        long wdx = wantX - (long)npc.PathWantX;
        long wdy = wantY - (long)npc.PathWantY;
        bool pathLegActive = npc.MoveActive && npc.MovePath.Count > 0;
        if (pathLegActive && wdx * wdx + wdy * wdy <= 80L * 80L)
            return;

        npc.PathWantX = wantX;
        npc.PathWantY = wantY;
        npc.PathWantZ = wantZ;
        StartNpcMove(npc, wantX, wantY, wantZ, now);
    }
}
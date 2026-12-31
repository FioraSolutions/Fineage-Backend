using Fineage.Zone.Geo;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius/aCis return-home: <c>Attackable.returnHome()</c> clears aggro and sets <c>MOVE_TO</c> spawn
/// (<c>L2Attackable.java:1272-1277</c>); town guards call the same when thinkActive finds no hated target
/// (<c>AttackableAI-autoAttackCondition-guard-excerpt.java:34-35</c>). Fineage keeps one shared path for
/// guards and monsters — no teleport on stall (contrast attack-timeout <see cref="TeleportHome"/>).
/// </summary>
public sealed partial class ZoneWorld
{
    static long HomeDistSq(ZoneEntity npc)
    {
        long dx = npc.X - (long)npc.HomeX;
        long dy = npc.Y - (long)npc.HomeY;
        return dx * dx + dy * dy;
    }

    /// <summary>
    /// Ground layer at <paramref name="x"/>/<paramref name="y"/> for multilayer geodata (Mobius <c>getHeight</c> /
    /// nearest layer to the Z hint). Without geo, the hint is the layer.
    /// </summary>
    int GeoGroundLayerAt(int x, int y, int zHint) =>
        _geo.HasGeo(x, y) ? _geo.GetHeight(x, y, zHint) : zHint;

    /// <summary>
    /// Whether the pawn is on its spawn tile and walkable geo layer (not a fixed Z delta constant).
    /// </summary>
    internal bool AtHome(ZoneEntity npc)
    {
        if (!npc.HomeSet)
            return true;
        if (npc.X != npc.HomeX || npc.Y != npc.HomeY)
            return false;
        int homeLayerZ = GeoGroundLayerAt(npc.HomeX, npc.HomeY, npc.HomeZ);
        // Nearest-layer lookup alone ignores floating Z; require the pawn to be on the spawn deck height.
        return Math.Abs(npc.Z - homeLayerZ) <= GeoEngine.SpawnZDeltaLimit;
    }

    void BeginReturnHomeWalk(ZoneEntity npc, long now)
    {
        npc.ReturnHomeProgressDistSq = HomeDistSq(npc);
        npc.ReturnHomeRetryAtMs = 0;
        SetReturningHome(npc, true);
        if (npc.Running)
        {
            npc.Running = false;
            FanoutMoveType(npc);
        }

        ZoneHotPathLogs.NpcReturnHome(npc.ObjectId, npc.X, npc.Y, npc.HomeX, npc.HomeY);
        StartNpcMove(npc, npc.HomeX, npc.HomeY, npc.HomeZ, now);
    }

    /// <summary>
    /// Drop return-home state when combat, death, teleport, or respawn takes over (aCis: new intention replaces <c>MOVE_TO</c>).
    /// </summary>
    internal void CancelReturnHome(ZoneEntity npc)
    {
        if (!npc.ReturningHome && npc.ReturnHomeProgressDistSq == 0 && npc.ReturnHomeRetryAtMs == 0)
            return;
        npc.ReturnHomeProgressDistSq = 0;
        npc.ReturnHomeRetryAtMs = 0;
        SetReturningHome(npc, false);
    }

    /// <summary>
    /// After a leg stops short of spawn: aCis re-issues <c>returnHome</c> on the next think tick (~1s), not a tight loop.
    /// Only retries when planar distance to home did not improve (stuck on geometry / MoveCheck clip).
    /// </summary>
    void TryStalledReturnHomeRecovery(ZoneEntity npc, long now)
    {
        if (!npc.ReturningHome || npc.PathfindPending || npc.MoveActive)
            return;
        if (AtHome(npc))
        {
            CancelReturnHome(npc);
            return;
        }

        long distSq = HomeDistSq(npc);
        if (distSq < npc.ReturnHomeProgressDistSq)
        {
            npc.ReturnHomeProgressDistSq = distSq;
            return;
        }

        if (now < npc.ReturnHomeRetryAtMs)
            return;

        // aCis L2Attackable.returnHome / guard thinkActive: same MOVE_TO intention again after the pause.
        npc.ReturnHomeRetryAtMs = now + RandomWalkThinkIntervalMs;
        StartNpcMove(npc, npc.HomeX, npc.HomeY, npc.HomeZ, now);
    }

    void FinishReturnHomeIfArrived(ZoneEntity npc, long now)
    {
        if (!npc.ReturningHome)
            return;
        if (AtHome(npc))
            CancelReturnHome(npc);
        else
            TryStalledReturnHomeRecovery(npc, now);
    }
}
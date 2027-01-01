using Fineage.QaBots.Motors;

namespace Fineage.QaBots.Oracle;

public readonly record struct ResolvedHuntTarget(
    HuntingGround Ground,
    int MobTemplateId,
    int AnchorX,
    int AnchorY,
    int AnchorZ);

/// <summary>Picks a <see cref="HuntingGroundCatalog"/> band for the player's level (data-only brain).</summary>
public static class HuntingGroundSelector
{
    public const int PreferredGroundMaxDetour2d = 12_000;
    public static HuntingGround Require(string groundId)
    {
        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (string.Equals(ground.Id, groundId, StringComparison.OrdinalIgnoreCase))
                return ground;
        }

        throw new InvalidOperationException(
            $"unknown hunting ground id '{groundId}' — valid: {string.Join(", ", HuntingGroundCatalog.All.Select(g => g.Id))}");
    }

    public static HuntingGround SelectForLevel(int playerLevel, string? preferredGroundId = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredGroundId))
            return Require(preferredGroundId);

        HuntingGround? best = null;
        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (playerLevel < ground.MinPlayerLevel || playerLevel > ground.MaxPlayerLevel)
                continue;
            if (best is null || ground.MaxPlayerLevel < best.Value.MaxPlayerLevel)
                best = ground;
        }

        if (best is null)
        {
            throw new InvalidOperationException(
                $"no HuntingGroundCatalog band covers player level {playerLevel}");
        }

        return best.Value;
    }

    public static HuntingGround SelectNearestForPosition(
        int x,
        int y,
        int z,
        int playerLevel,
        string? preferredGroundId = null)
    {
        if (StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z)
            && playerLevel >= 1
            && playerLevel <= 5)
            return Require("ti_einhovant_outskirts");

        if (ElvenVillageExits.IsInsideElvenVillagePeace(x, y, z)
            && playerLevel >= 4
            && playerLevel <= 12)
            return Require("elven_starting");

        HuntingGround? nearest = null;
        int nearestDist = int.MaxValue;
        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (playerLevel < ground.MinPlayerLevel || playerLevel > ground.MaxPlayerLevel)
                continue;
            int dist = MotorGeometry.Distance2d(x, y, ground.HuntAnchorX, ground.HuntAnchorY);
            if (dist < nearestDist)
            {
                nearestDist = dist;
                nearest = ground;
            }
        }

        if (!string.IsNullOrWhiteSpace(preferredGroundId))
        {
            var preferred = Require(preferredGroundId);
            if (playerLevel >= preferred.MinPlayerLevel && playerLevel <= preferred.MaxPlayerLevel)
            {
                int prefDist = MotorGeometry.Distance2d(x, y, preferred.HuntAnchorX, preferred.HuntAnchorY);
                if (prefDist <= nearestDist + PreferredGroundMaxDetour2d)
                    return preferred;
            }
        }

        return nearest ?? SelectForLevel(playerLevel, preferredGroundId);
    }

    public static int PrimaryMobId(HuntingGround ground)
    {
        if (ground.MobNpcIds.Count == 0)
            throw new InvalidOperationException($"hunting ground {ground.Id} has no mob npc ids");
        return ground.MobNpcIds[0];
    }

    public static ResolvedHuntTarget ResolveHuntTarget(
        int x,
        int y,
        int z,
        int playerLevel,
        string? preferredGroundId = null,
        Sdk.QaFailedMoveCoordinateIgnore? failedMoveCoordinates = null,
        TimeProvider? time = null,
        QaPeaceZoneExitProgress? peaceExit = null)
    {
        HuntingGround ground = SelectNearestForPosition(x, y, z, playerLevel, preferredGroundId);
        peaceExit?.SyncFromPosition(x, y, z);

        if (ElvenVillageExits.IsInsideElvenVillagePeace(x, y, z)
            || peaceExit?.RequiresElvenPolylineFirst(x, y, z) == true)
        {
            return ResolvePeaceZoneExitStep(
                ground,
                x,
                y,
                z,
                playerLevel,
                ElvenVillageExits.ResolveApproachWaypoints,
                ResolveElvenOutdoorPathDestination,
                failedMoveCoordinates,
                time,
                peaceExit,
                elvenPolylineFirst: true);
        }

        if (StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z) || QaTiMageStarterPeace.Contains(x, y, z))
        {
            if (peaceExit?.MageSchool == QaMageSchoolExitPhase.DoorCleared
                && StarterTempleExits.IsNearTalkingIslandMageSchoolExit(x, y, z)
                && TryResolveOutdoorMageHuntTarget(ground, x, y, z, playerLevel, out ResolvedHuntTarget outdoorExit))
            {
                return outdoorExit;
            }

            return ResolvePeaceZoneExitStep(
                ground,
                x,
                y,
                z,
                playerLevel,
                StarterTempleExits.ResolveMageStarterExitForward,
                ResolveMageOutdoorPathDestination,
                failedMoveCoordinates,
                time,
                peaceExit,
                elvenPolylineFirst: false);
        }

        if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(ground, x, y, z, playerLevel, out int mob, out int ax, out int ay, out int az))
            return new ResolvedHuntTarget(ground, mob, ax, ay, az);

        if (QaHuntingSpawnAnchorResolver.TryGetNearestMobSpawn(ground, x, y, out mob, out ax, out ay, out az))
            return new ResolvedHuntTarget(ground, mob, ax, ay, az);

        return new ResolvedHuntTarget(
            ground,
            PrimaryMobId(ground),
            ground.HuntAnchorX,
            ground.HuntAnchorY,
            ground.HuntAnchorZ);
    }

    static bool TryResolveOutdoorMageHuntTarget(
        HuntingGround ground,
        int fromX,
        int fromY,
        int fromZ,
        int playerLevel,
        out ResolvedHuntTarget target)
    {
        target = default;
        if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                ground,
                fromX,
                fromY,
                fromZ,
                playerLevel,
                out int mob,
                out int ax,
                out int ay,
                out int az)
            && !QaTiMageStarterPeace.Contains(ax, ay, az))
        {
            target = new ResolvedHuntTarget(ground, mob, ax, ay, az);
            return true;
        }

        if (QaHuntingSpawnAnchorResolver.TryGetNearestMobSpawn(
                ground,
                fromX,
                fromY,
                fromZ,
                playerLevel,
                out mob,
                out ax,
                out ay,
                out az)
            && !QaTiMageStarterPeace.Contains(ax, ay, az))
        {
            target = new ResolvedHuntTarget(ground, mob, ax, ay, az);
            return true;
        }

        return false;
    }

    delegate IReadOnlyList<StarterTempleExits.Waypoint> ResolveExitLegs(
        int fromX,
        int fromY,
        int fromZ,
        int destX,
        int destY,
        int destZ);

    delegate (int MobTemplateId, int DestX, int DestY, int DestZ) PathDestinationResolver(
        HuntingGround ground,
        int fromX,
        int fromY,
        int fromZ,
        int playerLevel);

    static ResolvedHuntTarget ResolvePeaceZoneExitStep(
        HuntingGround ground,
        int x,
        int y,
        int z,
        int playerLevel,
        ResolveExitLegs resolveExitLegs,
        PathDestinationResolver resolvePathDestination,
        Sdk.QaFailedMoveCoordinateIgnore? failedMoveCoordinates,
        TimeProvider? time,
        QaPeaceZoneExitProgress? peaceExit,
        bool elvenPolylineFirst)
    {
        (int mobId, int destX, int destY, int destZ) = resolvePathDestination(ground, x, y, z, playerLevel);
        bool mageDoorFirst = peaceExit?.RequiresMageDoorFirst(x, y, z) == true;
        bool forcePolyline = mageDoorFirst || elvenPolylineFirst;

        TimeProvider clock = time ?? TimeProvider.System;
        int exitDestX = destX;
        int exitDestY = destY;
        int exitDestZ = destZ;
        if (mageDoorFirst)
        {
            StarterTempleExits.Waypoint door = StarterTempleExits.TalkingIslandMageStarterExit[0];
            exitDestX = door.X;
            exitDestY = door.Y;
            exitDestZ = QaGeoEngine.SnapGroundZ(door.X, door.Y, z);
        }

        IReadOnlyList<StarterTempleExits.Waypoint> exitLegs = resolveExitLegs(x, y, z, exitDestX, exitDestY, exitDestZ);
        if (forcePolyline)
        {
            foreach (StarterTempleExits.Waypoint step in exitLegs)
            {
                if (failedMoveCoordinates?.IsIgnored(step.X, step.Y, clock) == true)
                    continue;
                int stepZ = QaGeoEngine.SnapGroundZ(step.X, step.Y, step.Z);
                return new ResolvedHuntTarget(ground, mobId, step.X, step.Y, stepZ);
            }

            if (mageDoorFirst)
            {
                StarterTempleExits.Waypoint door = StarterTempleExits.TalkingIslandMageStarterExit[0];
                if (failedMoveCoordinates?.IsIgnored(door.X, door.Y, clock) != true)
                {
                    int doorZ = QaGeoEngine.SnapGroundZ(door.X, door.Y, door.Z);
                    return new ResolvedHuntTarget(ground, mobId, door.X, door.Y, doorZ);
                }
            }
        }

        if (!forcePolyline
            && QaGeoEngine.TryResolveForwardPathStep(
                x,
                y,
                z,
                destX,
                destY,
                destZ,
                out int gx,
                out int gy,
                out int gz,
                failedMoveCoordinates,
                time)
            && !IsMageSchoolDoorHopToSkip(x, y, z, gx, gy, mageDoorFirst))
        {
            return new ResolvedHuntTarget(ground, mobId, gx, gy, gz);
        }

        foreach (StarterTempleExits.Waypoint step in exitLegs)
        {
            if (failedMoveCoordinates?.IsIgnored(step.X, step.Y, clock) == true)
                continue;
            if (IsMageSchoolDoorWaypoint(step.X, step.Y) && !mageDoorFirst)
                continue;
            int stepZ = QaGeoEngine.SnapGroundZ(step.X, step.Y, step.Z);
            return new ResolvedHuntTarget(ground, mobId, step.X, step.Y, stepZ);
        }

        if (failedMoveCoordinates?.IsIgnored(destX, destY, clock) != true)
            return new ResolvedHuntTarget(ground, mobId, destX, destY, destZ);

        if (QaGeoEngine.TryResolveForwardPathStep(
                x,
                y,
                z,
                destX,
                destY,
                destZ,
                out int ux,
                out int uy,
                out int uz,
                failedMoveCoordinates: null,
                time))
        {
            return new ResolvedHuntTarget(ground, mobId, ux, uy, uz);
        }

        return new ResolvedHuntTarget(ground, mobId, destX, destY, destZ);
    }

    static (int MobTemplateId, int DestX, int DestY, int DestZ) ResolveElvenOutdoorPathDestination(
        HuntingGround ground,
        int fromX,
        int fromY,
        int fromZ,
        int playerLevel)
    {
        if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                ground,
                fromX,
                fromY,
                fromZ,
                playerLevel,
                out int mob,
                out int ax,
                out int ay,
                out int az)
            && !ElvenVillageExits.IsInsideElvenVillagePeace(ax, ay, az))
            return (mob, ax, ay, az);

        return (PrimaryMobId(ground), ground.HuntAnchorX, ground.HuntAnchorY, ground.HuntAnchorZ);
    }

    static bool IsMageSchoolDoorWaypoint(int x, int y) =>
        x == StarterTempleExits.TalkingIslandMageStarterExit[0].X
        && y == StarterTempleExits.TalkingIslandMageStarterExit[0].Y;

    static bool IsMageSchoolDoorHopToSkip(int fromX, int fromY, int fromZ, int hopX, int hopY, bool mageSchoolInterior) =>
        !mageSchoolInterior
        && StarterTempleExits.IsInsideTalkingIslandMageStarter(fromX, fromY, fromZ)
        && IsMageSchoolDoorWaypoint(hopX, hopY);

    static (int MobTemplateId, int DestX, int DestY, int DestZ) ResolveMageOutdoorPathDestination(
        HuntingGround ground,
        int fromX,
        int fromY,
        int fromZ,
        int playerLevel)
    {
        if (TryResolveOutdoorMageHuntTarget(ground, fromX, fromY, fromZ, playerLevel, out ResolvedHuntTarget outdoor))
            return (outdoor.MobTemplateId, outdoor.AnchorX, outdoor.AnchorY, outdoor.AnchorZ);

        StarterTempleExits.Waypoint onward = StarterTempleExits.TalkingIslandMageStarterExit[^1];
        int onwardZ = QaGeoEngine.SnapGroundZ(onward.X, onward.Y, onward.Z);
        return (PrimaryMobId(ground), onward.X, onward.Y, onwardZ);
    }
}
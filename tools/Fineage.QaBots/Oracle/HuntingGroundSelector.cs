using Fineage.QaBots.Motors;
using Fineage.QaBots.Navigation;

namespace Fineage.QaBots.Oracle;

public readonly record struct ResolvedHuntTarget(
    HuntingGround Ground,
    int MobTemplateId,
    int DestX,
    int DestY,
    int DestZ,
    int StepX,
    int StepY,
    int StepZ)
{
    public int AnchorX => DestX;
    public int AnchorY => DestY;
    public int AnchorZ => DestZ;
};

/// <summary>Picks a <see cref="HuntingGroundCatalog"/> band for the player's level (data-only brain).</summary>
public static class HuntingGroundSelector
{
    public const int PreferredGroundMaxDetour2d = 12_000;
    public const int LocalHuntMaxWalk2d = 40_000;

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

    /// <summary>Nearest level-appropriate hunt anchor within <see cref="LocalHuntMaxWalk2d"/> (no cross-map ocean walks).</summary>
    public static HuntingGround SelectLocalForSpawn(int x, int y, int z, int playerLevel, string? starterVillage = null)
    {
        HuntingGround? nearest = null;
        int nearestDist = int.MaxValue;
        if (!string.IsNullOrEmpty(starterVillage))
        {
            foreach (var ground in HuntingGroundCatalog.All)
            {
                if (!string.Equals(ground.StarterVillage, starterVillage, StringComparison.OrdinalIgnoreCase))
                    continue;
                int dist = MotorGeometry.Distance2d(x, y, ground.HuntAnchorX, ground.HuntAnchorY);
                if (dist > LocalHuntMaxWalk2d || dist >= nearestDist)
                    continue;
                nearestDist = dist;
                nearest = ground;
            }

            if (nearest is not null)
                return nearest.Value;
        }

        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (playerLevel < ground.MinPlayerLevel || playerLevel > ground.MaxPlayerLevel)
                continue;
            int dist = MotorGeometry.Distance2d(x, y, ground.HuntAnchorX, ground.HuntAnchorY);
            if (dist > LocalHuntMaxWalk2d)
                continue;
            if (dist < nearestDist)
            {
                nearestDist = dist;
                nearest = ground;
            }
        }

        if (nearest is not null)
            return nearest.Value;

        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (playerLevel < ground.MinPlayerLevel || playerLevel > ground.MaxPlayerLevel)
                continue;
            int dist = MotorGeometry.Distance2d(x, y, ground.HuntAnchorX, ground.HuntAnchorY);
            if (dist > LocalHuntMaxWalk2d || dist >= nearestDist)
                continue;
            nearestDist = dist;
            nearest = ground;
        }

        return nearest ?? SelectNearestForPosition(x, y, z, playerLevel);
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
        TimeProvider? time = null)
    {
        HuntingGround ground = SelectNearestForPosition(x, y, z, playerLevel, preferredGroundId);
        (int mobId, int destX, int destY, int destZ) = ResolveOutdoorDestination(ground, x, y, z, playerLevel);

        if (!TryResolveApproachStep(x, y, z, destX, destY, destZ, out int stepX, out int stepY, out int stepZ)
            && !QaGeoNavigation.TryCapMoveStep(x, y, z, destX, destY, destZ, out stepX, out stepY, out stepZ))
        {
            stepX = destX;
            stepY = destY;
            stepZ = destZ;
        }

        TimeProvider clock = time ?? TimeProvider.System;
        if (failedMoveCoordinates?.IsIgnored(stepX, stepY, clock) == true)
        {
            if (failedMoveCoordinates.IsIgnored(destX, destY, clock))
            {
                if (TryResolveApproachStep(x, y, z, destX, destY, destZ, out stepX, out stepY, out stepZ))
                    return new ResolvedHuntTarget(ground, mobId, destX, destY, destZ, stepX, stepY, stepZ);
            }
            else
            {
                return new ResolvedHuntTarget(ground, mobId, destX, destY, destZ, destX, destY, destZ);
            }
        }

        return new ResolvedHuntTarget(ground, mobId, destX, destY, destZ, stepX, stepY, stepZ);
    }

    static bool TryResolveApproachStep(int x, int y, int z, int destX, int destY, int destZ, out int stepX, out int stepY, out int stepZ)
    {
        if (QaGeoNavigation.TryPlanNextLeg(x, y, z, PathGoal.Point(destX, destY, destZ), out stepX, out stepY, out stepZ))
            return true;

        return QaGeoNavigation.TryCapMoveStep(x, y, z, destX, destY, destZ, out stepX, out stepY, out stepZ);
    }

    static (int MobTemplateId, int DestX, int DestY, int DestZ) ResolveOutdoorDestination(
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
                out int az))
            return (mob, ax, ay, az);

        if (QaHuntingSpawnAnchorResolver.TryGetNearestMobSpawn(ground, fromX, fromY, out mob, out ax, out ay, out az))
            return (mob, ax, ay, az);

        return (PrimaryMobId(ground), ground.HuntAnchorX, ground.HuntAnchorY, ground.HuntAnchorZ);
    }
}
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
        string? preferredGroundId = null)
    {
        HuntingGround ground = SelectNearestForPosition(x, y, z, playerLevel, preferredGroundId);

        if (ElvenVillageExits.IsInsideElvenVillagePeace(x, y, z))
        {
            var probes = new List<(int Px, int Py, int Pz)> { (x, y, z) };
            IReadOnlyList<StarterTempleExits.Waypoint> exitLegs =
                ElvenVillageExits.ResolveApproachWaypoints(x, y, z, ground.HuntAnchorX, ground.HuntAnchorY, ground.HuntAnchorZ);
            if (exitLegs.Count > 0)
            {
                StarterTempleExits.Waypoint gate = exitLegs[^1];
                probes.Add((gate.X, gate.Y, gate.Z));
            }

            foreach ((int px, int py, int pz) in probes)
            {
                if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                        ground,
                        px,
                        py,
                        pz,
                        playerLevel,
                        out int elvenMob,
                        out int eax,
                        out int eay,
                        out int eaz)
                    && !ElvenVillageExits.IsInsideElvenVillagePeace(eax, eay, eaz))
                {
                    return new ResolvedHuntTarget(ground, elvenMob, eax, eay, eaz);
                }
            }

            foreach ((int px, int py, int pz) in probes)
            {
                if (QaHuntingSpawnAnchorResolver.TryGetNearestOutdoorMobSpawn(
                        ground,
                        px,
                        py,
                        pz,
                        playerLevel,
                        out int elvenMob,
                        out int eax,
                        out int eay,
                        out int eaz))
                {
                    return new ResolvedHuntTarget(ground, elvenMob, eax, eay, eaz);
                }
            }

            if (exitLegs.Count > 0)
            {
                StarterTempleExits.Waypoint step = exitLegs[0];
                return new ResolvedHuntTarget(ground, PrimaryMobId(ground), step.X, step.Y, step.Z);
            }
        }

        if (StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z))
        {
            int exitX = -88576;
            int exitY = 248162;
            int exitZ = QaGeoEngine.SnapGroundZ(exitX, exitY, z);
            int mobId = PrimaryMobId(ground);
            if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(ground, exitX, exitY, exitZ, playerLevel, out int outdoorMob, out _, out _, out _))
                mobId = outdoorMob;
            return new ResolvedHuntTarget(ground, mobId, exitX, exitY, exitZ);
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
}
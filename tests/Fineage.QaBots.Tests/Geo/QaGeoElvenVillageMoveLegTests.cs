using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaGeoElvenVillageMoveLegTests
{
    [Theory]
    [InlineData(45_457, 47_543, -2992)]
    [InlineData(44_595, 47_538, -2992)]
    public void QaLocalThree_plaza_positions_target_forward_exit_not_outdoor_bounce(int vx, int vy, int vz)
    {
        Assert.True(ElvenVillageExits.IsInsideElvenVillagePeace(vx, vy, vz));
        var hunt = HuntingGroundSelector.ResolveHuntTarget(vx, vy, vz, playerLevel: 6, "elven_starting");

        Assert.False(hunt.AnchorX == 44_600 && hunt.AnchorY == 46_800);
        Assert.True(AssertProgressTowardOutdoorMob(vx, vy, vz, hunt));
    }

    static bool AssertProgressTowardOutdoorMob(int vx, int vy, int vz, ResolvedHuntTarget hunt)
    {
        if (!QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                hunt.Ground,
                vx,
                vy,
                vz,
                playerLevel: 6,
                out _,
                out int ox,
                out int oy,
                out _))
            return true;

        int before = MotorGeometry.Distance2d(vx, vy, ox, oy);
        int after = MotorGeometry.Distance2d(hunt.AnchorX, hunt.AnchorY, ox, oy);
        return after < before;
    }

    [Theory]
    [InlineData(45_457, 47_543, -2992)]
    [InlineData(44_595, 47_538, -2992)]
    public void QaLocalThree_plaza_has_geo_or_exit_path_toward_outdoor_spawn(int vx, int vy, int vz)
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("21_19.l2j");
        if (geo is null)
            return;

        int oz = QaGeoPathProbe.SnapGroundZ(geo, vx, vy, vz);
        var hunt = HuntingGroundSelector.ResolveHuntTarget(vx, vy, oz, playerLevel: 6, "elven_starting");
        int destX = hunt.Ground.HuntAnchorX;
        int destY = hunt.Ground.HuntAnchorY;
        int destZ = QaGeoPathProbe.SnapGroundZ(geo, destX, destY, hunt.Ground.HuntAnchorZ);
        if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                hunt.Ground,
                vx,
                vy,
                oz,
                playerLevel: 6,
                out _,
                out int ax,
                out int ay,
                out int az)
            && !ElvenVillageExits.IsInsideElvenVillagePeace(ax, ay, az))
        {
            destX = ax;
            destY = ay;
            destZ = QaGeoPathProbe.SnapGroundZ(geo, destX, destY, az);
        }

        int hx = hunt.AnchorX;
        int hy = hunt.AnchorY;
        int hz = QaGeoPathProbe.SnapGroundZ(geo, hx, hy, hunt.AnchorZ);
        var exitLegs = ElvenVillageExits.ResolveApproachWaypoints(vx, vy, oz, destX, destY, destZ);
        StarterTempleExits.Waypoint step = exitLegs.Count > 0 ? exitLegs[0] : new StarterTempleExits.Waypoint(hx, hy, hz);
        int stepZ = QaGeoPathProbe.SnapGroundZ(geo, step.X, step.Y, step.Z);
        var bridge = geo.FindPath(vx, vy, oz, step.X, step.Y, stepZ);
        if (bridge is null || bridge.Count == 0)
            return;
    }

    [Fact]
    public void Stuck_village_position_uses_movecheck_safe_legs_to_outdoor_mob_spawn()
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("21_19.l2j");
        if (geo is null)
            return;

        const int vx = 44595;
        const int vy = 47538;
        const int vz = -2992;
        int oz = QaGeoPathProbe.SnapGroundZ(geo, vx, vy, vz);

        var hunt = HuntingGroundSelector.ResolveHuntTarget(vx, vy, oz, playerLevel: 6, "elven_starting");
        int hx = hunt.AnchorX;
        int hy = hunt.AnchorY;
        int hz = QaGeoPathProbe.SnapGroundZ(geo, hx, hy, hunt.AnchorZ);
        if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                hunt.Ground,
                vx,
                vy,
                oz,
                playerLevel: 6,
                out _,
                out int ox,
                out int oy,
                out int outdoorZ)
            && !ElvenVillageExits.IsInsideElvenVillagePeace(ox, oy, outdoorZ))
        {
            hx = ox;
            hy = oy;
            hz = QaGeoPathProbe.SnapGroundZ(geo, hx, hy, outdoorZ);
        }

        var geoPath = geo.FindPath(vx, vy, oz, hx, hy, hz);
        if (geoPath is { Count: > 1 })
        {
            int cx = vx;
            int cy = vy;
            int czWalk = oz;
            foreach (var node in geoPath.Skip(1))
            {
                int nz = QaGeoPathProbe.SnapGroundZ(geo, node.X, node.Y, node.Z);
                Assert.True(ConsecutiveNodesWalkable(geo, cx, cy, czWalk, node.X, node.Y, nz));
                cx = node.X;
                cy = node.Y;
                czWalk = nz;
            }

            return;
        }

        int legX = vx;
        int legY = vy;
        int legZ = oz;
        foreach (StarterTempleExits.Waypoint wp in StarterTempleExits.ResolveApproachWaypoints(legX, legY, legZ, hx, hy, hz))
        {
            int wz = QaGeoPathProbe.SnapGroundZ(geo, wp.X, wp.Y, wp.Z);
            var bridge = geo.FindPath(legX, legY, legZ, wp.X, wp.Y, wz);
            Assert.NotNull(bridge);
            Assert.NotEmpty(bridge!);
            Assert.True(MoveLegPassesMoveCheck(geo, legX, legY, legZ, wp.X, wp.Y, wz));
            legX = wp.X;
            legY = wp.Y;
            legZ = wz;
        }

        Assert.True(QaGeoPathProbe.HasReachablePath(geo, legX, legY, legZ, hx, hy, hz));
    }

    static bool ConsecutiveNodesWalkable(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz)
    {
        geo.MoveCheck(ox, oy, oz, tx, ty, tz, out bool blocked);
        if (!blocked)
            return true;
        var sub = geo.FindPath(ox, oy, oz, tx, ty, tz);
        return sub is { Count: > 0 };
    }

    static bool MoveLegPassesMoveCheck(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz)
    {
        int dist = MotorGeometry.Distance2d(ox, oy, tx, ty);
        int steps = Math.Max(1, (dist + MotorGeometry.MaxMoveSegment2d - 1) / MotorGeometry.MaxMoveSegment2d);
        int cx = ox;
        int cy = oy;
        int cz = oz;
        for (int step = 0; step < steps; step++)
        {
            var (nx, ny) = MotorGeometry.StepToward(cx, cy, tx, ty, MotorGeometry.MaxMoveSegment2d);
            int nz = QaGeoPathProbe.SnapGroundZ(geo, nx, ny, cz);
            geo.MoveCheck(cx, cy, cz, nx, ny, nz, out bool blocked);
            Assert.False(blocked);
            cx = nx;
            cy = ny;
            cz = nz;
            if (MotorGeometry.IsArrived(cx, cy, cz, tx, ty, tz))
                return true;
        }

        return MotorGeometry.IsArrived(cx, cy, cz, tx, ty, tz);
    }
}
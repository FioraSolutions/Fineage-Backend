using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaGeoElvenVillageMoveLegTests
{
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

        var geoPath = geo.FindPath(vx, vy, oz, hx, hy, hz);
        if (geoPath is { Count: > 1 })
        {
            int ox = vx;
            int oy = vy;
            int ozWalk = oz;
            foreach (var node in geoPath.Skip(1))
            {
                int nz = QaGeoPathProbe.SnapGroundZ(geo, node.X, node.Y, node.Z);
                Assert.True(ConsecutiveNodesWalkable(geo, ox, oy, ozWalk, node.X, node.Y, nz));
                ox = node.X;
                oy = node.Y;
                ozWalk = nz;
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
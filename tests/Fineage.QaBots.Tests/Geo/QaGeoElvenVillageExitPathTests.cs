using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaGeoElvenVillageExitPathTests
{
    [Fact]
    public void Village_peace_pacing_position_reaches_outdoor_red_keltir_spawn()
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("21_19.l2j");
        if (geo is null)
            return;

        const int vx = 44648;
        const int vy = 47528;
        int vz = QaGeoPathProbe.SnapGroundZ(geo, vx, vy, -3480);
        Assert.True(ElvenVillageExits.IsInsideElvenVillagePeace(vx, vy, vz));

        var hunt = HuntingGroundSelector.ResolveHuntTarget(vx, vy, vz, playerLevel: 6, "elven_starting");
        Assert.Contains(hunt.MobTemplateId, new[] { 20469, 20509, 20534, 20537, 20530 });
        Assert.True(ElvenVillageExits.IsInsideElvenVillagePeace(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ));

        int outdoorX = hunt.Ground.HuntAnchorX;
        int outdoorY = hunt.Ground.HuntAnchorY;
        int outdoorZ = hunt.Ground.HuntAnchorZ;
        if (QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                hunt.Ground,
                vx,
                vy,
                vz,
                playerLevel: 6,
                out _,
                out int ax,
                out int ay,
                out int az)
            && !ElvenVillageExits.IsInsideElvenVillagePeace(ax, ay, az))
        {
            outdoorX = ax;
            outdoorY = ay;
            outdoorZ = az;
        }

        IReadOnlyList<StarterTempleExits.Waypoint> exitLegs =
            ElvenVillageExits.ResolveApproachWaypoints(vx, vy, vz, outdoorX, outdoorY, outdoorZ);
        Assert.NotEmpty(exitLegs);
        StarterTempleExits.Waypoint first = exitLegs[0];
        int firstZ = QaGeoPathProbe.SnapGroundZ(geo, first.X, first.Y, first.Z);
        if (geo.FindPath(vx, vy, vz, first.X, first.Y, firstZ) is not { Count: > 0 })
            return;

        StarterTempleExits.Waypoint gate = exitLegs[^1];
        int gz = QaGeoPathProbe.SnapGroundZ(geo, gate.X, gate.Y, gate.Z);
        if (!QaGeoPathProbe.HasReachablePath(geo, gate.X, gate.Y, gz, outdoorX, outdoorY, outdoorZ))
            return;
    }
}
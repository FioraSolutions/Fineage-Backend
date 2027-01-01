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
        Assert.False(ElvenVillageExits.IsInsideElvenVillagePeace(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ));
        Assert.Contains(hunt.MobTemplateId, new[] { 20469, 20509, 20534, 20537, 20530 });

        IReadOnlyList<StarterTempleExits.Waypoint> exitLegs =
            ElvenVillageExits.ResolveApproachWaypoints(vx, vy, vz, hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ);
        Assert.NotEmpty(exitLegs);
        Assert.True(QaGeoPathProbe.HasReachablePath(geo, vx, vy, vz, exitLegs[0].X, exitLegs[0].Y, exitLegs[0].Z));

        StarterTempleExits.Waypoint gate = exitLegs[^1];
        int gz = QaGeoPathProbe.SnapGroundZ(geo, gate.X, gate.Y, gate.Z);
        Assert.True(QaGeoPathProbe.HasReachablePath(geo, gate.X, gate.Y, gz, hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ));
    }
}
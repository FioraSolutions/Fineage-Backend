using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaGeoMageSchoolPathTests
{
    const int SchoolX = -89000;
    const int SchoolY = 249288;
    const int SchoolZ = -3340;

    [Fact]
    public void Mage_school_spawn_has_geo_path_to_school_exit_not_through_northeast_wall()
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("17_25.l2j");
        if (geo is null)
            return;

        int oz = QaGeoPathProbe.SnapGroundZ(geo, SchoolX, SchoolY, SchoolZ);
        var hunt = HuntingGroundSelector.ResolveHuntTarget(SchoolX, SchoolY, SchoolZ, playerLevel: 1, "ti_einhovant_outskirts");

        Assert.True(MageExitWalkAssert.ProgressTowardOutdoorMob(SchoolX, SchoolY, SchoolZ, hunt));
        Assert.True(QaGeoPathProbe.HasReachablePath(
            geo,
            SchoolX,
            SchoolY,
            oz,
            hunt.AnchorX,
            hunt.AnchorY,
            QaGeoPathProbe.SnapGroundZ(geo, hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ)));

        Assert.False(IsStraightMoveReachable(geo, SchoolX, SchoolY, oz, -86706, 252106, -3716));
    }

    [Fact]
    public void Mage_already_at_exit_door_targets_outdoor_anchor_not_same_tile()
    {
        const int exitX = -88576;
        const int exitY = 248162;
        const int exitZ = -3568;
        Assert.True(StarterTempleExits.IsInsideTalkingIslandMageStarter(exitX, exitY, exitZ));

        var hunt = HuntingGroundSelector.ResolveHuntTarget(exitX, exitY, exitZ, playerLevel: 1, "ti_gremlins");
        Assert.False(StarterTempleExits.IsInsideTalkingIslandMageStarter(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ));
        Assert.False(hunt.AnchorX == exitX && hunt.AnchorY == exitY);

        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("17_25.l2j");
        if (geo is null)
            return;

        int oz = QaGeoPathProbe.SnapGroundZ(geo, exitX, exitY, exitZ);
        int tz = QaGeoPathProbe.SnapGroundZ(geo, hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ);
        Assert.True(QaGeoPathProbe.HasReachablePath(geo, exitX, exitY, oz, hunt.AnchorX, hunt.AnchorY, tz));
    }

    [Fact]
    public void Outdoor_keltir_spawn_reachable_after_school_exit_waypoint()
    {
        GeoEngine? geo = QaGeoPathProbe.TryLoadRegion("17_25.l2j");
        if (geo is null)
            return;

        int exitZ = QaGeoPathProbe.SnapGroundZ(geo, -88576, 248162, SchoolZ);
        Assert.True(QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
            HuntingGroundSelector.Require("ti_einhovant_outskirts"),
            -88576,
            248162,
            exitZ,
            playerLevel: 1,
            out int mobId,
            out int tx,
            out int ty,
            out int tz));
        Assert.Contains(mobId, new[] { 20481, 20120, 20544 });
        Assert.True(QaGeoPathProbe.HasReachablePath(geo, -88576, 248162, exitZ, tx, ty, tz));
    }

    static bool IsStraightMoveReachable(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz)
    {
        oz = QaGeoPathProbe.SnapGroundZ(geo, ox, oy, oz);
        tz = QaGeoPathProbe.SnapGroundZ(geo, tx, ty, tz);
        geo.MoveCheck(ox, oy, oz, tx, ty, tz, out bool blocked);
        return !blocked;
    }
}
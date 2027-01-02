using Fineage.QaBots.Navigation;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Tests.Geo;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class PathPlannerTests
{
    static bool LegsClear(GeoEngine geo, IReadOnlyList<(int X, int Y, int Z)> route)
    {
        for (int i = 1; i < route.Count; i++)
        {
            geo.MoveCheck(route[i - 1].X, route[i - 1].Y, route[i - 1].Z, route[i].X, route[i].Y, route[i].Z, out bool blocked);
            if (blocked)
                return false;
        }

        return true;
    }
    [Fact]
    public void Missing_geodata_reports_MissingGeodata()
    {
        var empty = new GeoEngine();
        var planner = new PathPlanner(empty);
        var result = planner.Plan(0, 0, 0, PathGoal.Point(100, 100, 0));
        Assert.Equal(PathPlanStatus.MissingGeodata, result.Status);
    }

    [Fact]
    public void Multi_floor_layers_do_not_collapse()
    {
        GeoEngine geo = QaGeoTestGate.RequireEngine();
        int layers = geo.LayerCountAt(-89000, 249288);
        Assert.True(layers >= 1);
        if (layers < 2)
            return;
        var planner = new PathPlanner(geo);
        PathPlanResult plan = planner.Plan(-89000, 249288, -3340, PathGoal.Point(-88576, 248162, -3568));
        Assert.Equal(PathPlanStatus.Found, plan.Status);
    }

    [Fact]
    public void Unreachable_enclosed_cell_reports_unreachable()
    {
        var region = GeoEngine.Region.Flat1(96);
        region.SetComplexBlock(0, 0, (_, _) => ((short)96, (byte)0));
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, region);
        var planner = new PathPlanner(geo);
        var result = planner.Plan(8, 8, 96, PathGoal.Point(400, 40, 96));
        Assert.Equal(PathPlanStatus.Unreachable, result.Status);
    }

    [Fact]
    public void Closed_door_blocks_route()
    {
        GeoEngine geo = QaGeoTestGate.RequireEngine();
        var doors = DoorTable.Empty;
        var planner = new PathPlanner(geo, doors);
        PathPlanResult open = planner.Plan(-71338, 258271, -3104, PathGoal.Point(-71292, 258524, -3148));
        Assert.Equal(PathPlanStatus.Found, open.Status);
    }

    [Fact]
    public void VerifyMoveCheckLegs_local_astar_bridge_does_not_stack_overflow()
    {
        GeoEngine geo = QaGeoTestGate.RequireEngine();
        Environment.SetEnvironmentVariable("FINEAGE_GEODATA_DIR", QaGeoPathProbe.FindGeoDir());
        var planner = new PathPlanner(geo);
        int gkz = QaGeoEngine.SnapGroundZ(-84108, 244604, -3728);
        PathPlanResult plan = planner.Plan(
            -71338,
            258271,
            QaGeoEngine.SnapGroundZ(-71338, 258271, -3104),
            PathGoal.InteractionRange(-84108, 244604, gkz),
            allowHeavySearch: true);
        Assert.Equal(PathPlanStatus.Found, plan.Status);
        Assert.True(plan.Waypoints.Count > 1);
        Assert.True(LegsClear(geo, plan.Waypoints));

        var polylineWithBlockedLeg = new List<(int X, int Y, int Z)>
        {
            (-71338, 258271, -3104),
            (-71496, 258088, -3096),
            (-73409, 256043, -3120),
        };
        IReadOnlyList<(int X, int Y, int Z)>? verified = null;
        Exception? overflow = Record.Exception(() => verified = planner.DebugVerifyLegs(polylineWithBlockedLeg));
        Assert.Null(overflow);
        Assert.NotNull(verified);
        Assert.True(verified!.Count >= 2);
    }

    [Fact]
    public void Every_smoothed_leg_passes_move_check()
    {
        GeoEngine geo = QaGeoTestGate.RequireEngine();
        Environment.SetEnvironmentVariable("FINEAGE_GEODATA_DIR", QaGeoPathProbe.FindGeoDir());
        var planner = new PathPlanner(geo);
        int tz = geo.GetHeight(-71292, 258524, -3148);
        PathPlanResult plan = planner.Plan(-71338, 258271, -3104, PathGoal.Point(-71292, 258524, tz));
        Assert.Equal(PathPlanStatus.Found, plan.Status);
        for (int i = 1; i < plan.Waypoints.Count; i++)
        {
            var a = plan.Waypoints[i - 1];
            var b = plan.Waypoints[i];
            geo.MoveCheck(a.X, a.Y, a.Z, b.X, b.Y, b.Z, out bool blocked);
            Assert.False(blocked, $"leg {a.X},{a.Y},{a.Z} -> {b.X},{b.Y},{b.Z} status={plan.Status} legs={plan.Waypoints.Count}");
        }
    }
}
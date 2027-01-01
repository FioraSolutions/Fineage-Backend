using Fineage.LoadTest.Travel;
using Fineage.QaBots.Navigation;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;
using Xunit;
using Xunit.Abstractions;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class SpawnPathPlannerDiagTests(ITestOutputHelper o)
{
    [Fact]
    public void Diag_starter_class_paths_to_gatekeeper_and_hunt()
    {
        var geo = QaGeoTestGate.RequireEngine();
        var gatekeepers = GatekeeperDirectory.Load(GatekeeperDirectory.ResolveDataDir(null));
        foreach (var (label, x, y, z, village, huntId) in new[]
                 {
                     ("class_0", -71338, 258271, -3104, "Talking Island", "ti_gremlins"),
                     ("class_10", -90875, 248162, -3570, "Talking Island", "ti_einhovant_outskirts"),
                     ("class_18", 46045, 41251, -3440, "Elven Village", "elven_starting"),
                     ("class_25", 46045, 41251, -3440, "Elven Village", "elven_starting"),
                 })
        {
            int oz = QaGeoEngine.SnapGroundZ(x, y, z);
            var gk = gatekeepers.NearestWithin(x, y);
            int gkz = QaGeoEngine.SnapGroundZ(gk.X, gk.Y, gk.Z);
            var planner = new PathPlanner(geo);
            var gkGoal = PathGoal.InteractionRange(gk.X, gk.Y, gkz);
            PathPlanResult toGk = planner.Plan(x, y, oz, gkGoal, allowHeavySearch: true);
            var ground = HuntingGroundSelector.SelectLocalForSpawn(x, y, z, 1, village);
            int hz = QaGeoEngine.SnapGroundZ(ground.HuntAnchorX, ground.HuntAnchorY, ground.HuntAnchorZ);
            var huntGoal = PathGoal.Point(ground.HuntAnchorX, ground.HuntAnchorY, hz);
            PathPlanResult toHunt = planner.Plan(x, y, oz, huntGoal, allowHeavySearch: true);
            o.WriteLine(
                $"{label} gk={toGk.Status} nodes={toGk.ExpandedNodes} wps={toGk.Waypoints.Count} hunt={ground.Id} {toHunt.Status} nodes={toHunt.ExpandedNodes} wps={toHunt.Waypoints.Count}");
            Assert.Equal(PathPlanStatus.Found, toGk.Status);
            Assert.Equal(PathPlanStatus.Found, toHunt.Status);
        }
    }
}
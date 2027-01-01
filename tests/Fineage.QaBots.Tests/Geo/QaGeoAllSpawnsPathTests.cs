using Fineage.LoadTest.Travel;
using Fineage.QaBots.Navigation;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Tests.Navigation;
using Fineage.Zone.Geo;
using Xunit;
using Xunit.Abstractions;

namespace Fineage.QaBots.Tests.Geo;

public sealed class QaGeoAllSpawnsPathTests
{
    readonly ITestOutputHelper _out;

    public QaGeoAllSpawnsPathTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void All_character_and_town_spawns_reach_gatekeeper_and_hunt_anchor()
    {
        GeoEngine geo = QaGeoTestGate.RequireEngine();
        Environment.SetEnvironmentVariable("FINEAGE_GEODATA_DIR", QaGeoPathProbe.FindGeoDir());
        string dataDir = GatekeeperDirectory.ResolveDataDir(null);
        var gatekeepers = GatekeeperDirectory.Load(dataDir);
        var failures = new List<string>();
        int passed = 0;
        var cases = QaSpawnPathTestCatalog.All();

        foreach (QaSpawnCase spawn in cases)
        {
            var planner = new PathPlanner(geo);
            int oz = QaGeoEngine.SnapGroundZ(spawn.X, spawn.Y, spawn.Z);
            var gk = gatekeepers.NearestWithin(spawn.X, spawn.Y);
            PathPlanResult toGk = planner.Plan(
                spawn.X,
                spawn.Y,
                oz,
                PathGoal.InteractionRange(gk.X, gk.Y, gk.Z),
                allowHeavySearch: false);
            if (toGk.Status != PathPlanStatus.Found
                || !SimulateFollower(toGk.Waypoints, geo, PathGoal.InteractionRange(gk.X, gk.Y, gk.Z)))
            {
                failures.Add($"{spawn.Label} gatekeeper:{gk.NpcId} status={toGk.Status}");
                continue;
            }

            var ground = HuntingGroundSelector.SelectNearestForPosition(spawn.X, spawn.Y, spawn.Z, spawn.Level);
            int hz = QaGeoEngine.SnapGroundZ(ground.HuntAnchorX, ground.HuntAnchorY, ground.HuntAnchorZ);
            var huntGoal = PathGoal.Point(ground.HuntAnchorX, ground.HuntAnchorY, hz);
            PathPlanResult toHunt = planner.Plan(spawn.X, spawn.Y, oz, huntGoal, allowHeavySearch: false);
            if (toHunt.Status != PathPlanStatus.Found
                || !SimulateFollower(toHunt.Waypoints, geo, huntGoal))
            {
                failures.Add($"{spawn.Label} hunt:{ground.Id} status={toHunt.Status}");
                continue;
            }

                passed++;
                _out.WriteLine($"PASS {spawn.Label}");
        }

        _out.WriteLine($"spawn path cases passed={passed} failed={failures.Count} total={cases.Count}");
        foreach (string line in failures.OrderBy(s => s, StringComparer.Ordinal))
            _out.WriteLine($"FAIL {line}");
        Assert.Empty(failures);
    }

    static bool SimulateFollower(IReadOnlyList<(int X, int Y, int Z)> route, GeoEngine geo, PathGoal goal)
    {
        if (route.Count == 0)
            return false;
        for (int i = 1; i < route.Count; i++)
        {
            var a = route[i - 1];
            var b = route[i];
            geo.MoveCheck(a.X, a.Y, a.Z, b.X, b.Y, b.Z, out bool blocked);
            if (blocked)
                return false;
        }

        var end = route[^1];
        return goal.Contains(end.X, end.Y, end.Z);
    }
}
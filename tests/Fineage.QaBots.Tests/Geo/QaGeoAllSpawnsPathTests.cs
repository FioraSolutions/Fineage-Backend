using System.Collections.Concurrent;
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
        var failures = new ConcurrentBag<string>();
        int skipped = 0;
        int passed = 0;
        var cases = QaSpawnPathTestCatalog.All();
        var toRun = new List<QaSpawnCase>();
        foreach (QaSpawnCase spawn in cases)
        {
            if (QaSpawnPathExclusions.IsExcluded(spawn.Label))
            {
                skipped++;
                continue;
            }

            if (!QaGeoEngine.InstanceHasGeo(geo, spawn.X, spawn.Y))
            {
                failures.Add($"{spawn.Label} MissingGeodata");
                continue;
            }

            toRun.Add(spawn);
        }

        var needHeavy = new ConcurrentBag<QaSpawnCase>();
        Parallel.ForEach(
            toRun,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8) },
            spawn =>
            {
                if (TrySpawnPaths(geo, gatekeepers, spawn, allowHeavySearch: false, out string? fail))
                {
                    Interlocked.Increment(ref passed);
                    return;
                }

                if (fail is not null)
                    failures.Add(fail);
                else
                    needHeavy.Add(spawn);
            });

        foreach (QaSpawnCase spawn in needHeavy)
        {
            if (TrySpawnPaths(geo, gatekeepers, spawn, allowHeavySearch: true, out string? fail))
                passed++;
            else if (fail is not null)
                failures.Add(fail);
        }

        _out.WriteLine(
            $"spawn path cases passed={passed} skipped={skipped} heavyRetry={needHeavy.Count} failed={failures.Count} total={cases.Count}");
        foreach (string line in failures.OrderBy(s => s, StringComparer.Ordinal))
            _out.WriteLine($"FAIL {line}");
        Assert.Empty(failures);
    }

    static bool TrySpawnPaths(
        GeoEngine geo,
        GatekeeperDirectory gatekeepers,
        QaSpawnCase spawn,
        bool allowHeavySearch,
        out string? failure)
    {
        failure = null;
        var planner = new PathPlanner(geo);
        int oz = QaGeoEngine.SnapGroundZ(spawn.X, spawn.Y, spawn.Z);
        var gk = gatekeepers.NearestWithin(spawn.X, spawn.Y);
        int gkz = QaGeoEngine.SnapGroundZ(gk.X, gk.Y, gk.Z);
        var gkGoal = PathGoal.InteractionRange(gk.X, gk.Y, gkz);
        PathPlanResult toGk = planner.Plan(spawn.X, spawn.Y, oz, gkGoal, allowHeavySearch);
        if (toGk.Status != PathPlanStatus.Found)
        {
            if (!allowHeavySearch)
                return false;
            failure = $"{spawn.Label} gatekeeper:{gk.NpcId} status={toGk.Status} wps={toGk.Waypoints.Count}";
            return false;
        }

        if (!SimulateFollower(toGk.Waypoints, geo, gkGoal))
        {
            if (!allowHeavySearch)
                return false;
            failure = $"{spawn.Label} gatekeeper:{gk.NpcId} status={toGk.Status} wps={toGk.Waypoints.Count}";
            return false;
        }

        string? village = StarterVillageFor(spawn.Label);
        HuntingGround ground = HuntingGroundSelector.SelectLocalForSpawn(spawn.X, spawn.Y, spawn.Z, spawn.Level, village);
        int hz = QaGeoEngine.SnapGroundZ(ground.HuntAnchorX, ground.HuntAnchorY, ground.HuntAnchorZ);
        var huntGoal = PathGoal.Point(ground.HuntAnchorX, ground.HuntAnchorY, hz);
        PathPlanResult toHunt = planner.Plan(spawn.X, spawn.Y, oz, huntGoal, allowHeavySearch);
        if (toHunt.Status != PathPlanStatus.Found || !SimulateFollower(toHunt.Waypoints, geo, huntGoal))
        {
            if (!allowHeavySearch)
                return false;
            failure = $"{spawn.Label} hunt:{ground.Id} status={toHunt.Status} wps={toHunt.Waypoints.Count}";
            return false;
        }

        return true;
    }

    static string? StarterVillageFor(string label)
    {
        if (label is "class_0" or "class_10")
            return "Talking Island";
        if (label is "class_18" or "class_25")
            return "Elven Village";
        if (label.StartsWith("class_", StringComparison.Ordinal))
        {
            if (label is "class_31" or "class_38" or "class_49")
                return "Dark Elven Village";
            if (label is "class_53")
                return "Dwarven Village";
            if (label is "class_44" or "class_123")
                return "Orc Village";
        }

        return null;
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
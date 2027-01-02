using Fineage.QaBots.Navigation;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class WorldRoutePlannerTests
{
    [Fact]
    public void Short_distance_skips_macro_planning()
    {
        var geo = new GeoEngine();
        var planner = new WorldRoutePlanner(geo);
        WorldRoutePlan plan = planner.Plan(0, 0, 0, 1000, 1000, 0, 1_000, playerLevel: 41);
        Assert.Equal(WorldRoutePlanStatus.NotNeeded, plan.Status);
    }

    [Fact]
    public void Expanded_plan_includes_gatekeeper_leg_when_macro_path_uses_teleport()
    {
        var geo = new GeoEngine();
        var graph = new MacroNavigationGraph(geo);
        var start = new MacroNode(new MacroNodeKey(0, 0, 0), 100, 100, 0);
        var mid = new MacroNode(new MacroNodeKey(4, 0, 0), 4500, 100, 0);
        var goal = new MacroNode(new MacroNodeKey(40, 0, 0), 41_000, 100, 0);
        var gk = new MacroGatekeeperEdge(
            mid.Key,
            goal.Key,
            30006,
            "NORMAL",
            1,
            4500,
            100,
            0,
            41_000,
            100,
            0,
            3600,
            false);
        graph.InjectNodeForTests(start, [new MacroGraphEdge(mid.Key, MacroEdgeKind.Walk, 5000, null)]);
        graph.InjectNodeForTests(
            mid,
            [new MacroGraphEdge(goal.Key, MacroEdgeKind.GatekeeperTeleport, 800, gk)]);
        graph.InjectNodeForTests(goal, []);

        var macroPlanner = new MacroPathPlanner(geo, graph);
        MacroPathPlanResult macro = macroPlanner.Plan(100, 100, 0, 41_000, 100, 0, 50_000, 41);
        Assert.Equal(MacroPathPlanStatus.Found, macro.Status);
        Assert.Contains(macro.Steps, s => s.IncomingEdge?.Kind == MacroEdgeKind.GatekeeperTeleport);

        var legs = new WorldRoutePlanner(geo).ExpandLegsForTests(graph, macro, 41_000, 100, 0);
        Assert.Contains(legs, l => l is WorldGatekeeperRouteLeg);
        Assert.Contains(legs, l => l is WorldWalkRouteLeg);
    }
}
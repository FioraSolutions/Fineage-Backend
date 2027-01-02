using Fineage.QaBots.Navigation;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class MacroPathPlannerTests
{
    static (MacroNavigationGraph Graph, MacroNodeKey A, MacroNodeKey B, MacroNodeKey C) BuildToyGraph()
    {
        var geo = new GeoEngine();
        var graph = new MacroNavigationGraph(geo);
        var a = new MacroNode( new MacroNodeKey(0, 0, 0), 100, 100, 0);
        var b = new MacroNode( new MacroNodeKey(1, 0, 0), 1200, 100, 0);
        var c = new MacroNode( new MacroNodeKey(2, 0, 0), 2300, 100, 0);
        graph.InjectNodeForTests(a, [new MacroGraphEdge(b.Key, MacroEdgeKind.Walk, 1100, null)]);
        graph.InjectNodeForTests(b, [new MacroGraphEdge(c.Key, MacroEdgeKind.Walk, 1100, null)]);
        graph.InjectNodeForTests(c, []);
        var gk = new MacroGatekeeperEdge(
            b.Key,
            c.Key,
            30006,
            "NORMAL",
            0,
            1150,
            100,
            0,
            2250,
            100,
            0,
            quotedAdenaFee: 5000,
            requiresNoblesse: false);
        graph.InjectNodeForTests(
            b,
            [
                new MacroGraphEdge(c.Key, MacroEdgeKind.Walk, 1100, null),
                new MacroGraphEdge(c.Key, MacroEdgeKind.GatekeeperTeleport, 400, gk),
            ]);
        return (graph, a.Key, b.Key, c.Key);
    }

    [Fact]
    public void Prefers_teleport_when_adena_sufficient_and_walk_is_longer()
    {
        var (graph, _, _, c) = BuildToyGraph();
        var geo = new GeoEngine();
        var planner = new MacroPathPlanner(geo, graph);
        MacroPathPlanResult plan = planner.Plan(
            startX: 100,
            startY: 100,
            startZ: 0,
            goalX: 2300,
            goalY: 100,
            goalZ: 0,
            currentAdena: 10_000,
            playerLevel: 41);
        Assert.Equal(MacroPathPlanStatus.Found, plan.Status);
        Assert.True(plan.AdenaSpent >= 5000);
        Assert.Equal(c, plan.Steps[^1].Node);
        Assert.Contains(plan.Steps, s => s.IncomingEdge?.Kind == MacroEdgeKind.GatekeeperTeleport);
    }

    [Fact]
    public void Falls_back_to_walk_when_gatekeeper_unaffordable()
    {
        var (graph, _, _, _) = BuildToyGraph();
        var geo = new GeoEngine();
        var planner = new MacroPathPlanner(geo, graph);
        MacroPathPlanResult plan = planner.Plan(
            100,
            100,
            0,
            2300,
            100,
            0,
            currentAdena: 100,
            playerLevel: 41);
        Assert.Equal(MacroPathPlanStatus.Found, plan.Status);
        Assert.Equal(0, plan.AdenaSpent);
        Assert.DoesNotContain(plan.Steps, s => s.IncomingEdge?.Kind == MacroEdgeKind.GatekeeperTeleport);
    }

    [Fact]
    public void Walk_only_plan_skips_gatekeeper_edges()
    {
        var (graph, _, _, c) = BuildToyGraph();
        var geo = new GeoEngine();
        var planner = new MacroPathPlanner(geo, graph);
        MacroPathPlanResult plan = planner.PlanWalkOnly(100, 100, 0, 2300, 100, 0);
        Assert.Equal(MacroPathPlanStatus.Found, plan.Status);
        Assert.Equal(c, plan.Steps[^1].Node);
        Assert.DoesNotContain(plan.Steps, s => s.IncomingEdge?.Kind == MacroEdgeKind.GatekeeperTeleport);
    }
}
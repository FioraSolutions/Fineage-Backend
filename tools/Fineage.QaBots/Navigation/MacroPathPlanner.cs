using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

/// <summary>Hierarchical macro A* over <see cref="MacroNavigationGraph"/> with adena-budgeted teleports.</summary>
public sealed class MacroPathPlanner
{
    public const int MaxExpandedStates = 24_000;

    readonly MacroNavigationGraph _graph;
    readonly GeoEngine _geo;

    public MacroPathPlanner(GeoEngine geo, MacroNavigationGraph graph)
    {
        ArgumentNullException.ThrowIfNull(geo);
        ArgumentNullException.ThrowIfNull(graph);
        _geo = geo;
        _graph = graph;
    }

    public MacroPathPlanResult PlanWalkOnly(int startX, int startY, int startZ, int goalX, int goalY, int goalZ) =>
        PlanCore(startX, startY, startZ, goalX, goalY, goalZ, currentAdena: 0, allowTeleports: false);

    public MacroPathPlanResult Plan(
        int startX,
        int startY,
        int startZ,
        int goalX,
        int goalY,
        int goalZ,
        long currentAdena,
        int playerLevel,
        bool noblesse = false,
        bool subClassActive = false)
    {
        _ = playerLevel;
        _ = noblesse;
        _ = subClassActive;
        MacroPathPlanResult walk = PlanCore(startX, startY, startZ, goalX, goalY, goalZ, currentAdena, allowTeleports: false);
        MacroPathPlanResult walkAndGk = PlanCore(startX, startY, startZ, goalX, goalY, goalZ, currentAdena, allowTeleports: true);
        if (walk.Status != MacroPathPlanStatus.Found)
            return walkAndGk;
        if (walkAndGk.Status != MacroPathPlanStatus.Found)
            return walk;
        return walkAndGk.TotalCost + 1f < walk.TotalCost ? walkAndGk : walk;
    }

    MacroPathPlanResult PlanCore(
        int startX,
        int startY,
        int startZ,
        int goalX,
        int goalY,
        int goalZ,
        long currentAdena,
        bool allowTeleports)
    {
        MacroNode start;
        MacroNode goal;
        try
        {
            start = _graph.RequireNode(startX, startY, startZ);
            goal = _graph.RequireNode(goalX, goalY, goalZ);
        }
        catch (InvalidOperationException)
        {
            if (!QaGeoEngine.InstanceHasGeo(_geo, startX, startY) || !QaGeoEngine.InstanceHasGeo(_geo, goalX, goalY))
                return MacroPathPlanResult.MissingGeo();
            return MacroPathPlanResult.Unreachable();
        }

        if (start.Key == goal.Key)
            return MacroPathPlanResult.Found([new MacroPathStep(start.Key, null)], 0, 0);

        var frontier = new PriorityQueue<State, float>();
        var bestCost = new Dictionary<State, float>();
        var cameFrom = new Dictionary<State, (State Prev, MacroGraphEdge Edge)>();
        var startState = new State(start.Key, 0);
        frontier.Enqueue(startState, 0);
        bestCost[startState] = 0;
        int expanded = 0;

        while (frontier.TryDequeue(out State state, out _))
        {
            if (expanded++ > MaxExpandedStates)
                break;
            if (!bestCost.TryGetValue(state, out float g))
                continue;
            if (state.Node == goal.Key)
            {
                long adenaSpent = state.AdenaSpent;
                return MacroPathPlanResult.Found(Reconstruct(cameFrom, state), adenaSpent, g);
            }

            foreach (MacroGraphEdge edge in _graph.OutEdges(state.Node))
            {
                if (!allowTeleports && edge.Kind == MacroEdgeKind.GatekeeperTeleport)
                    continue;
                long nextAdena = state.AdenaSpent;
                if (edge.Kind == MacroEdgeKind.GatekeeperTeleport)
                {
                    if (edge.AdenaFee > currentAdena - state.AdenaSpent)
                        continue;
                    nextAdena += edge.AdenaFee;
                }

                float nextCost = g + edge.WalkCost;
                var next = new State(edge.To, nextAdena);
                if (bestCost.TryGetValue(next, out float prev) && nextCost >= prev - 0.01f)
                    continue;
                bestCost[next] = nextCost;
                cameFrom[next] = (state, edge);
                float h = Heuristic(edge.To, goal);
                frontier.Enqueue(next, nextCost + h);
            }
        }

        return MacroPathPlanResult.Unreachable();
    }

    float Heuristic(MacroNodeKey node, MacroNode goal)
    {
        if (!_graph.TryGetNode(node, out MacroNode? n))
            return 0;
        return n.Distance2dTo(goal);
    }

    static List<MacroPathStep> Reconstruct(Dictionary<State, (State Prev, MacroGraphEdge Edge)> cameFrom, State end)
    {
        var rev = new List<MacroPathStep>();
        var cur = end;
        while (cameFrom.TryGetValue(cur, out var link))
        {
            rev.Add(new MacroPathStep(cur.Node, link.Edge));
            cur = link.Prev;
        }

        rev.Add(new MacroPathStep(cur.Node, null));
        rev.Reverse();
        return rev;
    }

    readonly record struct State(MacroNodeKey Node, long AdenaSpent);
}
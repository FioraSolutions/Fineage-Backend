using Fineage.Game.Services;
using Fineage.LoadTest.Travel;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

/// <summary>Macro path + leg expansion into walk and gatekeeper execution steps.</summary>
public sealed class WorldRoutePlanner
{
    public const int MinWorldDistanceForMacro = 9_000;

    readonly GeoEngine _geo;

    public WorldRoutePlanner(GeoEngine geo) => _geo = geo;

    public WorldRoutePlan Plan(
        int startX,
        int startY,
        int startZ,
        int goalX,
        int goalY,
        int goalZ,
        long currentAdena,
        int playerLevel,
        bool noblesse = false,
        bool subClassActive = false,
        string? dataDir = null,
        DateTimeOffset? quoteTime = null)
    {
        if (Motors.MotorGeometry.Distance2d(startX, startY, goalX, goalY) < MinWorldDistanceForMacro)
            return WorldRoutePlan.NotNeeded();

        string resolved = GatekeeperDirectory.ResolveDataDir(dataDir);
        var catalog = TeleportCatalog.Load(resolved);
        var directory = GatekeeperDirectory.Load(resolved);
        var edges = MacroGatekeeperEdgeIndex.Build(
            catalog,
            directory,
            quoteTime ?? DateTimeOffset.UtcNow,
            playerLevel,
            noblesse,
            subClassActive,
            _geo);
        var graph = new MacroNavigationGraph(_geo, edges);
        var macroPlanner = new MacroPathPlanner(_geo, graph);
        MacroPathPlanResult macro = macroPlanner.Plan(
            startX,
            startY,
            startZ,
            goalX,
            goalY,
            goalZ,
            currentAdena,
            playerLevel,
            noblesse,
            subClassActive);

        if (macro.Status == MacroPathPlanStatus.MissingGeodata)
            return WorldRoutePlan.MissingGeo();
        if (macro.Status != MacroPathPlanStatus.Found)
            return WorldRoutePlan.Unreachable();

        var legs = ExpandLegs(graph, macro, goalX, goalY, goalZ);
        return WorldRoutePlan.Found(legs, macro.AdenaSpent, macro.TotalCost);
    }

    internal List<WorldRouteLeg> ExpandLegsForTests(
        MacroNavigationGraph graph,
        MacroPathPlanResult macro,
        int goalX,
        int goalY,
        int goalZ) => ExpandLegs(graph, macro, goalX, goalY, goalZ);

    List<WorldRouteLeg> ExpandLegs(
        MacroNavigationGraph graph,
        MacroPathPlanResult macro,
        int goalX,
        int goalY,
        int goalZ)
    {
        var legs = new List<WorldRouteLeg>();
        if (macro.Steps.Count <= 1)
        {
            legs.Add(new WorldWalkRouteLeg(goalX, goalY, goalZ, PathGoal.Point(goalX, goalY, goalZ)));
            return legs;
        }

        for (int i = 1; i < macro.Steps.Count; i++)
        {
            MacroGraphEdge? edge = macro.Steps[i].IncomingEdge;
            if (edge?.Kind == MacroEdgeKind.GatekeeperTeleport && edge.Gatekeeper is { } gk)
            {
                legs.Add(new WorldGatekeeperRouteLeg(gk, edge.AdenaFee));
                continue;
            }

            if (!graph.TryGetNode(macro.Steps[i].Node, out MacroNode? node))
                continue;
            int az = QaGeoEngine.SnapGroundZ(node.AnchorX, node.AnchorY, node.AnchorZ);
            legs.Add(new WorldWalkRouteLeg(node.AnchorX, node.AnchorY, az, PathGoal.Point(node.AnchorX, node.AnchorY, az)));
        }

        int gz = QaGeoEngine.SnapGroundZ(goalX, goalY, goalZ);
        legs.Add(new WorldWalkRouteLeg(goalX, goalY, gz, PathGoal.Point(goalX, goalY, gz)));
        return legs;
    }
}
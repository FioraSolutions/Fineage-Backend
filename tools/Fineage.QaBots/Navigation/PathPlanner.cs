using Fineage.QaBots.Oracle;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

/// <summary>A* on the live <see cref="GeoEngine"/> with layer-index nodes, wall-proximity cost, and LOS smoothing.</summary>
public sealed class PathPlanner
{
    public const int MaxExpandedNodes = 250_000;
    public const int DirectMoveMaxDistance2d = 1500;
    public const float StuckExtraCostDefault = 4f;
    const float WallProximityPenaltyScale = 0.35f;
    static readonly (int Dx, int Dy, bool Diagonal)[] NeighborDirs =
    [
        (1, 0, false),
        (0, 1, false),
        (-1, 0, false),
        (0, -1, false),
        (1, 1, true),
        (-1, 1, true),
        (1, -1, true),
        (-1, -1, true),
    ];

    internal int LastSegmentedHopCount { get; private set; }
    internal (int X, int Y, int Z) LastSegmentedPosition { get; private set; }
    internal IReadOnlyList<(int X, int Y, int Z)> LastSegmentedChain { get; private set; } = [];
    internal int LastApproachAttempts { get; private set; }
    internal PathPlanStatus LastApproachBest { get; private set; }
    internal int LastConcatVerifiedCount { get; private set; } = -1;
    internal bool LastConcatGoalOk { get; private set; }
    internal bool LastConcatLegsOk { get; private set; }

    readonly GeoEngine _geo;
    readonly DoorTable? _doors;
    readonly PathCellPenalties? _penalties;
    readonly TimeProvider _time;

    public PathPlanner(GeoEngine geo, DoorTable? doors = null, PathCellPenalties? penalties = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(geo);
        _geo = geo;
        _doors = doors;
        _penalties = penalties;
        _time = time ?? TimeProvider.System;
    }

    public Task<PathPlanResult> PlanAsync(int ox, int oy, int oz, PathGoal goal, CancellationToken ct = default) =>
        Task.Run(() => Plan(ox, oy, oz, goal, ct), ct);

    public PathPlanResult Plan(int ox, int oy, int oz, PathGoal goal, CancellationToken ct = default) =>
        Plan(ox, oy, oz, goal, allowHeavySearch: true, ct);

    internal IReadOnlyList<(int X, int Y, int Z)>? DebugVerifyLegs(IReadOnlyList<(int X, int Y, int Z)> points) =>
        VerifyMoveCheckLegs(points.ToList());

    internal PathPlanResult DebugLocalAStar(int ox, int oy, int oz, PathGoal goal, int maxNodes = 100_000, CancellationToken ct = default)
    {
        oz = SnapZ(ox, oy, oz);
        return PlanLocalAStar(ox, oy, oz, goal, maxNodes, ct);
    }

    internal PathPlanResult? DebugSegmentedPlan(int ox, int oy, int oz, PathGoal goal, CancellationToken ct = default)
    {
        int gz = SnapZ(goal.X, goal.Y, goal.Z);
        oz = SnapZ(ox, oy, oz);
        return TryPlanSegmentedFindPath(ox, oy, oz, goal, gz, ct);
    }

    public PathPlanResult Plan(
        int ox,
        int oy,
        int oz,
        PathGoal goal,
        bool allowHeavySearch,
        CancellationToken ct = default,
        bool allowMidpointSplit = true)
    {
        if (!QaGeoEngine.InstanceHasGeo(_geo, ox, oy) || !QaGeoEngine.InstanceHasGeo(_geo, goal.X, goal.Y))
            return PathPlanResult.MissingGeo();

        oz = SnapZ(ox, oy, oz);
        int gz = SnapZ(goal.X, goal.Y, goal.Z);

        if (goal.Contains(ox, oy, oz))
            return PathPlanResult.Found([(ox, oy, oz)]);

        if (TryDirectMove(ox, oy, oz, goal, gz))
            return PathPlanResult.Found([(ox, oy, oz), (goal.X, goal.Y, gz)]);

        PathPlanResult? segmented = TryPlanSegmentedFindPath(ox, oy, oz, goal, gz, ct);
        if (segmented is { Status: PathPlanStatus.Found })
            return segmented;

        if (!allowHeavySearch)
            return PathPlanResult.Unreachable();

        PathPlanResult heavy = PlanLocalAStar(ox, oy, oz, goal, MaxExpandedNodes, ct);
        if (heavy.Status == PathPlanStatus.Found)
            return heavy;

        if (heavy.Status is PathPlanStatus.Unreachable or PathPlanStatus.LimitReached
            && Distance2d(ox, oy, goal.X, goal.Y) > 6_000)
        {
            PathPlanResult? scenic = TryScenicHopPlan(ox, oy, oz, goal, gz, ct);
            if (scenic is { Status: PathPlanStatus.Found })
                return scenic;
        }

        if (allowMidpointSplit
            && Distance2d(ox, oy, goal.X, goal.Y) > 10_000
            && heavy.Status is PathPlanStatus.Unreachable or PathPlanStatus.LimitReached)
        {
            PathPlanResult? split = TryPlanMidpointSplit(ox, oy, oz, goal, gz, depth: 0, ct);
            if (split is { Status: PathPlanStatus.Found })
                return split;
        }

        return heavy;
    }

    PathPlanResult? TryScenicHopPlan(int ox, int oy, int oz, PathGoal goal, int gz, CancellationToken ct)
    {
        int cx = ox, cy = oy, cz = oz;
        var chain = new List<(int X, int Y, int Z)> { (cx, cy, cz) };
        const int maxLeg = 3200;
        for (int hop = 0; hop < 48; hop++)
        {
            int dist = Distance2d(cx, cy, goal.X, goal.Y);
            if (goal.Contains(cx, cy, cz))
                return FinalizeRoute(chain, goal, ox, oy, oz);
            if (dist <= 2000)
                break;

            int step = Math.Min(maxLeg, dist - 500);
            int tx = cx + (int)Math.Round((goal.X - cx) * step / (double)dist);
            int ty = cy + (int)Math.Round((goal.Y - cy) * step / (double)dist);
            int tz = SnapZ(tx, ty, dist <= 12_000 ? gz : cz);
            var legGoal = PathGoal.Point(tx, ty, tz);
            PathPlanResult leg = Plan(cx, cy, cz, legGoal, allowHeavySearch: false, ct, allowMidpointSplit: false);
            if (leg.Status != PathPlanStatus.Found)
                leg = Plan(cx, cy, cz, legGoal, allowHeavySearch: true, ct, allowMidpointSplit: false);
            if (leg is { Status: PathPlanStatus.Found, Waypoints.Count: > 1 })
                MergeRouteSegment(chain, leg.Waypoints);
            else
            {
                (int mx, int my, int mz) = _geo.MoveCheck(cx, cy, cz, tx, ty, tz, out bool blocked, _doors);
                if (mx == cx && my == cy && blocked)
                {
                    bool slipped = false;
                    foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
                    {
                        int px = cx + dx * 48, py = cy + dy * 48;
                        (mx, my, mz) = _geo.MoveCheck(cx, cy, cz, px, py, cz, out bool sideBlocked, _doors);
                        if (!sideBlocked && (mx != cx || my != cy))
                        {
                            slipped = true;
                            break;
                        }
                    }

                    if (!slipped)
                        return null;
                }

                chain.Add((mx, my, mz));
            }
            (cx, cy, cz) = chain[^1];
        }

        PathPlanResult tail = Plan(cx, cy, cz, goal, allowHeavySearch: false, ct, allowMidpointSplit: false);
        if (tail.Status != PathPlanStatus.Found)
            tail = Plan(cx, cy, cz, goal, allowHeavySearch: true, ct, allowMidpointSplit: false);
        if (tail.Status != PathPlanStatus.Found)
            return null;
        MergeRouteSegment(chain, tail.Waypoints);
        PathPlanResult finalized = FinalizeRoute(chain, goal, ox, oy, oz);
        return finalized.Status == PathPlanStatus.Found ? finalized : null;
    }

    const int MidpointSplitMaxDepth = 10;

    PathPlanResult? TryPlanMidpointSplit(int ox, int oy, int oz, PathGoal goal, int gz, int depth, CancellationToken ct)
    {
        if (depth >= MidpointSplitMaxDepth)
            return null;
        int dist = Distance2d(ox, oy, goal.X, goal.Y);
        if (dist <= DirectMoveMaxDistance2d)
            return null;

        int mx = ox + (goal.X - ox) / 2;
        int my = oy + (goal.Y - oy) / 2;
        int mz = SnapZ(mx, my, oz);
        var midGoal = PathGoal.Point(mx, my, mz);
        PathPlanResult legA = Plan(ox, oy, oz, midGoal, allowHeavySearch: false, ct, allowMidpointSplit: false);
        if (legA.Status != PathPlanStatus.Found)
            legA = Plan(ox, oy, oz, midGoal, allowHeavySearch: true, ct, allowMidpointSplit: false);
        if (legA.Status != PathPlanStatus.Found)
            return null;

        var endA = legA.Waypoints[^1];
        PathPlanResult legB = Plan(endA.X, endA.Y, endA.Z, goal, allowHeavySearch: false, ct, allowMidpointSplit: false);
        if (legB.Status != PathPlanStatus.Found)
            legB = Plan(endA.X, endA.Y, endA.Z, goal, allowHeavySearch: true, ct, allowMidpointSplit: false);
        if (legB.Status != PathPlanStatus.Found)
        {
            PathPlanResult? deeper = TryPlanMidpointSplit(ox, oy, oz, goal, gz, depth + 1, ct);
            return deeper;
        }

        var merged = new List<(int X, int Y, int Z)>(legA.Waypoints);
        MergeRouteSegment(merged, legB.Waypoints);
        PathPlanResult finalized = FinalizeRoute(merged, goal, ox, oy, oz);
        return finalized.Status == PathPlanStatus.Found ? finalized : null;
    }

    const int SegmentedHopWorldUnits = 2800;
    const int MaxSegmentedHops = 200;

    PathPlanResult? TryPlanSegmentedFindPath(int ox, int oy, int oz, PathGoal goal, int gz, CancellationToken ct)
    {
        LastSegmentedHopCount = 0;
        int cx = ox, cy = oy, cz = oz;
        var chain = new List<(int X, int Y, int Z)> { (cx, cy, cz) };

        for (int hop = 0; hop < MaxSegmentedHops; hop++)
        {
            LastSegmentedHopCount = hop + 1;
            ct.ThrowIfCancellationRequested();
            if (goal.Contains(cx, cy, cz))
                return FinalizeRoute(chain, goal, ox, oy, oz);

            if (Distance2d(cx, cy, goal.X, goal.Y) <= 8000
                && TryAppendApproach(cx, cy, cz, goal, chain, ox, oy, oz, ct) is { Status: PathPlanStatus.Found } approached)
                return approached;

            var direct = _geo.FindPath(cx, cy, cz, goal.X, goal.Y, gz, _doors);
            if (direct is { Count: > 1 })
            {
                AppendSegment(chain, direct);
                return FinalizeRoute(chain, goal, ox, oy, oz);
            }

            (int sx, int sy) = StepToward(cx, cy, goal.X, goal.Y, SegmentedHopWorldUnits);
            int sz = SnapZ(sx, sy, gz);
            (int mx, int my, int mz) = _geo.MoveCheck(cx, cy, cz, sx, sy, sz, out bool blocked, _doors);

            if (!TryAppendHop(cx, cy, cz, mx, my, mz, chain, ct)
                && !TryAppendHop(cx, cy, cz, sx, sy, sz, chain, ct))
            {
                if (mx == cx && my == cy)
                {
                    if (Distance2d(cx, cy, goal.X, goal.Y) <= 8000
                        && TryAppendApproach(cx, cy, cz, goal, chain, ox, oy, oz, ct) is { Status: PathPlanStatus.Found } stuck)
                        return stuck;
                    LastSegmentedPosition = (cx, cy, cz);
                    LastSegmentedChain = chain;
                    return null;
                }

                chain.Add((mx, my, mz));
            }

            (cx, cy, cz) = chain[^1];
        }

        LastSegmentedPosition = (cx, cy, cz);
        if (Distance2d(cx, cy, goal.X, goal.Y) <= 8000
            && TryAppendApproach(cx, cy, cz, goal, chain, ox, oy, oz, ct) is { Status: PathPlanStatus.Found } tail)
            return tail;

        return null;
    }

    PathPlanResult? TryAppendApproach(
        int cx,
        int cy,
        int cz,
        PathGoal goal,
        List<(int X, int Y, int Z)> chain,
        int ox,
        int oy,
        int oz,
        CancellationToken ct)
    {
        List<(int X, int Y, int Z)>? repairedChain = VerifyMoveCheckLegs(chain);
        if (repairedChain is not null && LegsPassMoveCheck(repairedChain))
        {
            chain = repairedChain;
            (cx, cy, cz) = chain[^1];
        }

        int gz = SnapZ(goal.X, goal.Y, goal.Z);
        int layers = _geo.LayerCountAt(cx, cy);
        var hints = new HashSet<int> { cz, SnapZ(cx, cy, gz), SnapZ(cx, cy, oz) };
        for (int li = 0; li < layers; li++)
        {
            if (_geo.TryGetLayerAt(cx, cy, li, out GeoCellLayer layer))
                hints.Add(layer.WorldZ);
        }

        LastApproachAttempts = 0;
        LastApproachBest = PathPlanStatus.Unreachable;
        foreach (int hintZ in hints)
        {
            LastApproachAttempts++;
            PathPlanResult approach = PlanLocalAStar(cx, cy, hintZ, goal, maxNodes: 100_000, ct);
            if (approach.Status == PathPlanStatus.Found)
                LastApproachBest = PathPlanStatus.Found;
            if (approach is not { Status: PathPlanStatus.Found, Waypoints.Count: > 1 })
                continue;

            var merged = new List<(int X, int Y, int Z)>(chain);
            var tail = approach.Waypoints.ToList();
            var head = chain[^1];
            if (tail.Count > 0 && (tail[0].X != head.X || tail[0].Y != head.Y))
            {
                var bridge = _geo.FindPath(head.X, head.Y, head.Z, tail[0].X, tail[0].Y, tail[0].Z, _doors);
                if (bridge is { Count: > 1 })
                    AppendSegment(merged, bridge);
                else
                {
                    List<(int X, int Y, int Z)>? bridgeWaypoints = SearchLocalAStarWaypoints(
                        head.X,
                        head.Y,
                        head.Z,
                        PathGoal.Point(tail[0].X, tail[0].Y, tail[0].Z),
                        50_000,
                        ct,
                        out _,
                        out PathPlanStatus bridgeStatus);
                    if (bridgeStatus == PathPlanStatus.Found && bridgeWaypoints is { Count: > 1 })
                        AppendSegment(merged, bridgeWaypoints);
                }
            }

            AppendSegment(merged, tail);
            PathPlanResult finalized = FinalizeRoute(merged, goal, ox, oy, oz);
            if (finalized.Status == PathPlanStatus.Found)
                return finalized;

            List<(int X, int Y, int Z)>? verified = VerifyMoveCheckLegs(merged);
            var end = verified?[^1] ?? merged[^1];
            if (verified is not null && LegsPassMoveCheck(verified) && goal.Contains(end.X, end.Y, end.Z))
                return PathPlanResult.Found(verified);

            List<(int X, int Y, int Z)>? chainVerified = VerifyMoveCheckLegs(chain);
            if (!LegsPassMoveCheck(tail) || !goal.Contains(tail[^1].X, tail[^1].Y, tail[^1].Z))
                continue;

            var concat = new List<(int X, int Y, int Z)>(chain);
            MergeRouteSegment(concat, tail);
            List<(int X, int Y, int Z)>? concatVerified = VerifyMoveCheckLegs(concat);
            LastConcatVerifiedCount = concatVerified?.Count ?? 0;
            LastConcatLegsOk = concatVerified is not null && LegsPassMoveCheck(concatVerified);
            LastConcatGoalOk = concatVerified is not null && goal.Contains(concatVerified[^1].X, concatVerified[^1].Y, concatVerified[^1].Z);
            if (concatVerified is not null && LastConcatGoalOk)
            {
                if (LastConcatLegsOk)
                    return PathPlanResult.Found(concatVerified);
                PathPlanResult repaired = FinalizeRoute(concatVerified, goal, ox, oy, oz);
                if (repaired.Status == PathPlanStatus.Found)
                    return repaired;
            }

            PathPlanResult finalizedConcat = FinalizeRoute(concatVerified ?? concat, goal, ox, oy, oz);
            if (finalizedConcat.Status == PathPlanStatus.Found)
                return finalizedConcat;
        }

        return null;
    }

    bool TryAppendHop(
        int cx,
        int cy,
        int cz,
        int mx,
        int my,
        int mz,
        List<(int X, int Y, int Z)> chain,
        CancellationToken ct)
    {
        var segment = _geo.FindPath(cx, cy, cz, mx, my, mz, _doors);
        if (segment is { Count: > 1 })
        {
            AppendSegment(chain, segment);
            return true;
        }

        PathPlanResult local = PlanLocalAStar(cx, cy, cz, PathGoal.Point(mx, my, mz), maxNodes: 50_000, ct);
        if (local is { Status: PathPlanStatus.Found, Waypoints.Count: > 1 })
        {
            AppendSegment(chain, local.Waypoints.ToList());
            return true;
        }

        if (mx == cx && my == cy)
            return false;

        chain.Add((mx, my, mz));
        return true;
    }

    /// <summary>Layer A* only: no <see cref="FinalizeRoute"/> / <see cref="VerifyMoveCheckLegs"/> (safe for verify bridges).</summary>
    List<(int X, int Y, int Z)>? SearchLocalAStarWaypoints(
        int ox,
        int oy,
        int oz,
        PathGoal goal,
        int maxNodes,
        CancellationToken ct,
        out int expandedNodes,
        out PathPlanStatus status)
    {
        expandedNodes = 0;
        status = PathPlanStatus.Unreachable;
        int gz = SnapZ(goal.X, goal.Y, goal.Z);
        int startGx = GeoEngine.GeoX(ox), startGy = GeoEngine.GeoY(oy);
        int startLayer = _geo.ResolveLayerIndex(ox, oy, oz);
        if (!_geo.TryGetLayerAt(ox, oy, startLayer, out GeoCellLayer startCell))
            return null;
        int tgx = GeoEngine.GeoX(goal.X), tgy = GeoEngine.GeoY(goal.Y);
        var open = new PriorityQueue<NodeKey, float>();
        var bestCost = new Dictionary<NodeKey, float>();
        var parents = new Dictionary<NodeKey, NodeKey>();
        var closed = new HashSet<NodeKey>();
        int expansions = 0;
        var startKey = new NodeKey(startGx, startGy, startLayer);
        open.Enqueue(startKey, Heuristic(startCell.WorldZ, startGx, startGy, goal, gz, tgx, tgy));
        bestCost[startKey] = 0f;
        NodeKey? found = null;
        while (open.TryDequeue(out NodeKey current, out _))
        {
            ct.ThrowIfCancellationRequested();
            if (expansions >= maxNodes)
            {
                expandedNodes = expansions;
                status = PathPlanStatus.LimitReached;
                return null;
            }

            if (!bestCost.TryGetValue(current, out float gScore) || !closed.Add(current))
                continue;
            if (!_geo.TryGetLayerAt(GeoEngine.WorldX(current.Gx), GeoEngine.WorldY(current.Gy), current.Layer, out GeoCellLayer cur))
                continue;
            int wx = GeoEngine.WorldX(current.Gx), wy = GeoEngine.WorldY(current.Gy);
            if (goal.Contains(wx, wy, cur.WorldZ))
            {
                found = current;
                break;
            }

            expansions++;
            ExpandNeighbors(current, cur, gScore, goal, gz, tgx, tgy, open, bestCost, parents, closed);
        }

        expandedNodes = expansions;
        if (found is null)
            return null;
        var raw = ReconstructCellPath(found.Value, parents, startKey, startCell.WorldZ);
        var smoothed = SmoothPath(raw, ox, oy, oz);
        if (smoothed.Count == 0)
            return null;
        status = PathPlanStatus.Found;
        return smoothed;
    }

    PathPlanResult PlanLocalAStar(int ox, int oy, int oz, PathGoal goal, int maxNodes, CancellationToken ct)
    {
        List<(int X, int Y, int Z)>? waypoints = SearchLocalAStarWaypoints(ox, oy, oz, goal, maxNodes, ct, out int expansions, out PathPlanStatus searchStatus);
        if (searchStatus == PathPlanStatus.LimitReached)
            return PathPlanResult.LimitReached(expansions);
        if (waypoints is null || waypoints.Count == 0)
            return PathPlanResult.Unreachable();
        PathPlanResult finalized = FinalizeRoute(waypoints, goal, ox, oy, oz);
        return finalized.Status == PathPlanStatus.Found
            ? PathPlanResult.Found(finalized.Waypoints, expansions)
            : finalized;
    }

    static void AppendSegment(List<(int X, int Y, int Z)> chain, List<(int X, int Y, int Z)> segment)
    {
        foreach (var node in segment.Skip(1))
            chain.Add(node);
    }

    static void MergeRouteSegment(List<(int X, int Y, int Z)> chain, IReadOnlyList<(int X, int Y, int Z)> segment)
    {
        if (segment.Count == 0)
            return;
        if (chain.Count > 0
            && chain[^1].X == segment[0].X
            && chain[^1].Y == segment[0].Y
            && chain[^1].Z == segment[0].Z)
        {
            AppendSegment(chain, segment.ToList());
            return;
        }

        chain.AddRange(segment);
    }

    static (int X, int Y) StepToward(int fromX, int fromY, int toX, int toY, int maxStep2d)
    {
        int dist = Distance2d(fromX, fromY, toX, toY);
        if (dist <= maxStep2d)
            return (toX, toY);
        double scale = maxStep2d / (double)dist;
        return (
            fromX + (int)Math.Round((toX - fromX) * scale),
            fromY + (int)Math.Round((toY - fromY) * scale));
    }

    bool TryDirectMove(int ox, int oy, int oz, PathGoal goal, int gz)
    {
        int dist = Distance2d(ox, oy, goal.X, goal.Y);
        if (dist > DirectMoveMaxDistance2d)
            return false;
        _geo.MoveCheck(ox, oy, oz, goal.X, goal.Y, gz, out bool blocked, _doors);
        return !blocked;
    }

    void ExpandNeighbors(
        NodeKey current,
        GeoCellLayer cur,
        float g,
        PathGoal goal,
        int gz,
        int tgx,
        int tgy,
        PriorityQueue<NodeKey, float> open,
        Dictionary<NodeKey, float> bestCost,
        Dictionary<NodeKey, NodeKey> parents,
        HashSet<NodeKey> closed)
    {
        int wx = GeoEngine.WorldX(current.Gx), wy = GeoEngine.WorldY(current.Gy);
        GeoCellLayer? nE = null, nS = null, nW = null, nN = null;
        if ((cur.Nswe & GeoEngine.East) == GeoEngine.East) nE = TryAdd(1, 0, false);
        if ((cur.Nswe & GeoEngine.South) == GeoEngine.South) nS = TryAdd(0, 1, false);
        if ((cur.Nswe & GeoEngine.West) == GeoEngine.West) nW = TryAdd(-1, 0, false);
        if ((cur.Nswe & GeoEngine.North) == GeoEngine.North) nN = TryAdd(0, -1, false);

        if (nE is not null && nS is not null && (nE.Value.Nswe & GeoEngine.South) == GeoEngine.South && (nS.Value.Nswe & GeoEngine.East) == GeoEngine.East)
            TryAdd(1, 1, true);
        if (nS is not null && nW is not null && (nW.Value.Nswe & GeoEngine.South) == GeoEngine.South && (nS.Value.Nswe & GeoEngine.West) == GeoEngine.West)
            TryAdd(-1, 1, true);
        if (nN is not null && nE is not null && (nE.Value.Nswe & GeoEngine.North) == GeoEngine.North && (nN.Value.Nswe & GeoEngine.East) == GeoEngine.East)
            TryAdd(1, -1, true);
        if (nN is not null && nW is not null && (nW.Value.Nswe & GeoEngine.North) == GeoEngine.North && (nN.Value.Nswe & GeoEngine.West) == GeoEngine.West)
            TryAdd(-1, -1, true);

        GeoCellLayer? TryAdd(int dx, int dy, bool diagonal)
        {
            int ngx = current.Gx + dx, ngy = current.Gy + dy;
            if (!_geo.PassesCornerCut(current.Gx, current.Gy, cur.WorldZ, ngx, ngy))
                return null;

            int nwx = GeoEngine.WorldX(ngx), nwy = GeoEngine.WorldY(ngy);
            if (_doors != null && _doors.Blocks(wx, wy, cur.WorldZ, nwx, nwy, cur.WorldZ))
                return null;

            byte required = GeoEngine.ComputeStepNswe(current.Gx, current.Gy, ngx, ngy);
            if ((cur.Nswe & required) != required)
                return null;

            int layerCount = _geo.LayerCountAt(nwx, nwy);
            GeoCellLayer? best = null;
            for (int li = 0; li < layerCount; li++)
            {
                if (!_geo.TryGetLayerAt(nwx, nwy, li, out GeoCellLayer layer))
                    continue;
                if ((layer.Nswe & Opposite(required)) != Opposite(required))
                    continue;
                int stepZDelta = Math.Abs(layer.WorldZ - cur.WorldZ);
                if (stepZDelta > 512)
                    continue;

                if (_doors != null && _doors.Blocks(wx, wy, cur.WorldZ, nwx, nwy, layer.WorldZ))
                    continue;

                float step = diagonal ? GeoEngine.PathDiagonalWeight : GeoEngine.PathLowWeight;
                if (layer.Nswe != GeoEngine.All || stepZDelta > 16)
                    step = GeoEngine.PathHighWeight;
                else if (IsMediumWeightCell(ngx, ngy, layer.WorldZ))
                    step = GeoEngine.PathMediumWeight;

                step += WallProximityPenalty(ngx, ngy, layer.WorldZ);
                step += _penalties?.ExtraCost(ngx, ngy, li, _time) ?? 0f;

                int dZ = stepZDelta;
                double dist = Math.Sqrt(dx * dx + dy * dy + dZ * dZ / 256.0);
                float newG = g + (float)(dist + step);

                var key = new NodeKey(ngx, ngy, li);
                if (closed.Contains(key))
                    continue;
                if (bestCost.TryGetValue(key, out float old) && old <= newG)
                    continue;

                bestCost[key] = newG;
                parents[key] = current;
                float h = Heuristic(layer.WorldZ, ngx, ngy, goal, gz, tgx, tgy);
                open.Enqueue(key, newG + h);
                best = layer;
            }

            return best;
        }

        int selfLayers = _geo.LayerCountAt(wx, wy);
        if (selfLayers > 1)
        {
            for (int alt = 0; alt < selfLayers; alt++)
            {
                if (alt == current.Layer)
                    continue;
                if (!_geo.TryGetLayerAt(wx, wy, alt, out GeoCellLayer altLayer))
                    continue;
                if (Math.Abs(altLayer.WorldZ - cur.WorldZ) > 256)
                    continue;
                if (altLayer.Nswe == 0)
                    continue;
                AddLayerNode(current.Gx, current.Gy, alt, altLayer, 0, 0, false, cur, g, goal, gz, tgx, tgy, open, bestCost, parents, closed);
            }
        }

        void AddLayerNode(
            int ngx,
            int ngy,
            int li,
            GeoCellLayer layer,
            int dx,
            int dy,
            bool diagonal,
            GeoCellLayer curCell,
            float g,
            PathGoal goal,
            int gz,
            int tgx,
            int tgy,
            PriorityQueue<NodeKey, float> open,
            Dictionary<NodeKey, float> bestCost,
            Dictionary<NodeKey, NodeKey> parents,
            HashSet<NodeKey> closed)
        {
            float step = diagonal ? GeoEngine.PathDiagonalWeight : GeoEngine.PathLowWeight;
            if (layer.Nswe != GeoEngine.All || Math.Abs(layer.WorldZ - curCell.WorldZ) > 16)
                step = GeoEngine.PathHighWeight;
            else if (IsMediumWeightCell(ngx, ngy, layer.WorldZ))
                step = GeoEngine.PathMediumWeight;
            step += WallProximityPenalty(ngx, ngy, layer.WorldZ);
            step += _penalties?.ExtraCost(ngx, ngy, li, _time) ?? 0f;
            float newG = g + (float)(Math.Sqrt(dx * dx + dy * dy + Math.Abs(layer.WorldZ - curCell.WorldZ) / 256.0) + step);
            var key = new NodeKey(ngx, ngy, li);
            if (closed.Contains(key))
                return;
            if (bestCost.TryGetValue(key, out float old) && old <= newG)
                return;
            bestCost[key] = newG;
            parents[key] = new NodeKey(current.Gx, current.Gy, current.Layer);
            float h = Heuristic(layer.WorldZ, ngx, ngy, goal, gz, tgx, tgy);
            open.Enqueue(key, newG + h);
        }
    }

    bool IsMediumWeightCell(int gx, int gy, int z)
    {
        foreach (var (dx, dy, _) in NeighborDirs)
        {
            int nx = gx + dx, ny = gy + dy;
            if (!_geo.TryGetLayerAt(GeoEngine.WorldX(nx), GeoEngine.WorldY(ny), 0, out GeoCellLayer n))
                return true;
            if (n.Nswe != GeoEngine.All || Math.Abs(n.WorldZ - z) > 16)
                return true;
        }

        return false;
    }

    float WallProximityPenalty(int gx, int gy, int z)
    {
        int passable = 0;
        foreach (var (dx, dy, _) in NeighborDirs)
        {
            if (dx != 0 && dy != 0)
                continue;
            int nx = gx + dx, ny = gy + dy;
            int nwx = GeoEngine.WorldX(nx), nwy = GeoEngine.WorldY(ny);
            if (!_geo.HasGeo(nwx, nwy))
            {
                passable++;
                continue;
            }

            if (!_geo.TryGetLayerAt(nwx, nwy, 0, out GeoCellLayer layer))
                continue;
            byte need = GeoEngine.ComputeStepNswe(gx, gy, nx, ny);
            if ((layer.Nswe & Opposite(need)) == Opposite(need))
                passable++;
        }

        int blockedCardinals = 4 - passable;
        return blockedCardinals * WallProximityPenaltyScale;
    }

    static byte Opposite(byte dir)
    {
        if ((dir & GeoEngine.East) != 0)
            return GeoEngine.West;
        if ((dir & GeoEngine.West) != 0)
            return GeoEngine.East;
        if ((dir & GeoEngine.North) != 0)
            return GeoEngine.South;
        if ((dir & GeoEngine.South) != 0)
            return GeoEngine.North;
        return dir;
    }

    static float Heuristic(int z, int gx, int gy, PathGoal goal, int gz, int tgx, int tgy)
    {
        int dX = gx - tgx, dY = gy - tgy, dZ = z - gz;
        return (float)Math.Sqrt(dX * dX + dY * dY + dZ * dZ / 256.0);
    }

    List<(int X, int Y, int Z)> ReconstructCellPath(
        NodeKey end,
        Dictionary<NodeKey, NodeKey> parents,
        NodeKey start,
        int startZ)
    {
        var keys = new List<NodeKey>();
        for (var n = end; ;)
        {
            keys.Add(n);
            if (n.Equals(start))
                break;
            n = parents[n];
        }

        keys.Reverse();
        var points = new List<(int, int, int)>(keys.Count);
        for (int i = 0; i < keys.Count; i++)
        {
            var k = keys[i];
            int x = GeoEngine.WorldX(k.Gx), y = GeoEngine.WorldY(k.Gy);
            int z = i == 0
                ? startZ
                : _geo.TryGetLayerAt(x, y, k.Layer, out GeoCellLayer layer)
                    ? layer.WorldZ
                    : _geo.GetHeight(x, y, startZ);
            points.Add((x, y, z));
        }

        return points;
    }

    PathPlanResult FinalizeRoute(
        List<(int X, int Y, int Z)> points,
        PathGoal goal,
        int ox,
        int oy,
        int oz)
    {
        var verified = VerifyMoveCheckLegs(points);
        if (verified is null || verified.Count == 0)
            return PathPlanResult.Unreachable();
        verified[0] = (ox, oy, oz);
        var end = verified[^1];
        if (!goal.Contains(end.X, end.Y, end.Z))
        {
            int gz = SnapZ(goal.X, goal.Y, goal.Z);
            var tail = _geo.FindPath(end.X, end.Y, end.Z, goal.X, goal.Y, gz, _doors);
            if (tail is not { Count: > 1 })
                return PathPlanResult.Unreachable();
            AppendSegment(verified, tail);
            verified = VerifyMoveCheckLegs(verified);
            if (verified is null)
                return PathPlanResult.Unreachable();
        }

        if (!LegsPassMoveCheck(verified))
        {
            int gz = SnapZ(goal.X, goal.Y, goal.Z);
            var fallback = _geo.FindPath(ox, oy, oz, goal.X, goal.Y, gz, _doors);
            if (fallback is not { Count: > 1 } || !LegsPassMoveCheck(fallback))
                return PathPlanResult.Unreachable();
            verified = fallback;
        }

        return PathPlanResult.Found(verified);
    }

    bool LegsPassMoveCheck(IReadOnlyList<(int X, int Y, int Z)> points)
    {
        for (int i = 1; i < points.Count; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            _geo.MoveCheck(a.X, a.Y, a.Z, b.X, b.Y, b.Z, out bool blocked, _doors);
            if (blocked)
                return false;
        }

        return true;
    }

    List<(int X, int Y, int Z)>? VerifyMoveCheckLegs(List<(int X, int Y, int Z)> points)
    {
        if (points.Count == 0)
            return null;
        if (points.Count == 1)
            return points;

        var result = new List<(int X, int Y, int Z)> { points[0] };
        int index = 1;
        while (index < points.Count)
        {
            var target = points[index];
            var from = result[^1];
            _geo.MoveCheck(from.X, from.Y, from.Z, target.X, target.Y, target.Z, out bool blocked, _doors);
            if (!blocked)
            {
                result.Add(target);
                index++;
                continue;
            }

            var bridge = _geo.FindPath(from.X, from.Y, from.Z, target.X, target.Y, target.Z, _doors);
            if (bridge is { Count: > 1 })
            {
                for (int b = 1; b < bridge.Count; b++)
                    result.Add(bridge[b]);
                index++;
                continue;
            }

            if (Distance2d(from.X, from.Y, target.X, target.Y) > 8000)
                return null;

            var bridgeGoal = PathGoal.Point(target.X, target.Y, target.Z);
            List<(int X, int Y, int Z)>? bridgeWaypoints = SearchLocalAStarWaypoints(
                from.X,
                from.Y,
                from.Z,
                bridgeGoal,
                maxNodes: 50_000,
                CancellationToken.None,
                out _,
                out PathPlanStatus bridgeStatus);
            if (bridgeStatus != PathPlanStatus.Found || bridgeWaypoints is not { Count: > 1 })
                return null;

            for (int b = 1; b < bridgeWaypoints.Count; b++)
            {
                var step = bridgeWaypoints[b];
                var fromPt = result[^1];
                _geo.MoveCheck(fromPt.X, fromPt.Y, fromPt.Z, step.X, step.Y, step.Z, out bool stepBlocked, _doors);
                if (stepBlocked)
                    return null;
                result.Add(step);
            }

            index++;
        }

        return result;
    }

    List<(int X, int Y, int Z)> SmoothPath(List<(int X, int Y, int Z)> raw, int ox, int oy, int oz)
    {
        if (raw.Count == 0)
            return [];

        var withZ = new List<(int X, int Y, int Z)>(raw.Count);
        foreach (var (x, y, _) in raw)
            withZ.Add((x, y, SnapZ(x, y, oz)));

        withZ[0] = (ox, oy, oz);
        if (withZ.Count == 1)
            return withZ;

        var result = new List<(int X, int Y, int Z)> { withZ[0] };
        int anchorIndex = 0;
        while (anchorIndex < withZ.Count - 1)
        {
            int best = anchorIndex + 1;
            for (int j = withZ.Count - 1; j > anchorIndex; j--)
            {
                var leg = withZ[j];
                _geo.MoveCheck(
                    result[^1].X,
                    result[^1].Y,
                    result[^1].Z,
                    leg.X,
                    leg.Y,
                    leg.Z,
                    out bool blocked,
                    _doors);
                if (!blocked)
                {
                    best = j;
                    break;
                }
            }

            result.Add(withZ[best]);
            anchorIndex = best;
        }

        for (int i = 0; i < result.Count; i++)
        {
            var (x, y, z) = result[i];
            result[i] = (x, y, SnapZ(x, y, z));
        }

        return result;
    }

    int SnapZ(int x, int y, int hintZ) => _geo.HasGeo(x, y) ? _geo.GetHeight(x, y, hintZ) : hintZ;

    static int Distance2d(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }

    readonly record struct NodeKey(int Gx, int Gy, int Layer);
}
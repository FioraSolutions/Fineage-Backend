namespace Fineage.Zone.Geo;

/// <summary>
/// One route search over geo cells, resumable between ticks. The search itself is a 1:1 port of Mobius
/// <c>CellNodeBuffer.findPath</c> (CellNodeBuffer.java:64-334) + <c>getNeighbors</c> (:129-190) + <c>addNode</c>
/// (:246-311) + <c>getCost</c> (:317-334): the open set is a chain sorted by Mobius cost
/// (<c>sqrt(dx²+dy²+dz²/256) + weight</c>), nodes are never relaxed once created (<c>cost &gt;= 0</c> skips,
/// CellNode.java:29), and the search stops when the current node sits on the target cell within 64 Z
/// (:73-77) or after 3500 iterations (:66). Fineage deviations are only the resumable tick budget
/// (Mobius finishes inside <c>moveToLocation</c>) and the door check (Mobius has none inside the search;
/// Fineage <see cref="DoorTable"/> clips legs, so a closed-door step is refused exactly once here).
/// <para>
/// Node Z/NSWE come from Mobius <c>NodeLoc.set</c> (NodeLoc.java:36-45): nearest layer to the hinted Z,
/// NSWE of that layer. The hint is the parent node's Z for neighbours, the snapped origin/target Z for the
/// ends — chained exactly like the buffer threads <c>_current.Z</c> through <c>getNode(x,y,z)</c>.
/// </summary>
public sealed class GeoPathSearch
{
    public enum Status
    {
        /// <summary>The budget ran out with nodes still open; call <see cref="Step"/> again.</summary>
        Running,
        Found,
        /// <summary>No route: the open chain emptied (Mobius <c>_current.getNext() == null</c>).</summary>
        NoRoute,
        /// <summary>The node cap was reached; treated as "no route", like Mobius running out of iterations.</summary>
        Exhausted,
    }

    // Mobius Config.java:2544-2549 defaults (single source; see GeoEngine.Path*Weights).
    const float LowWeight = GeoEngine.PathLowWeight;
    const float MediumWeight = GeoEngine.PathMediumWeight;
    const float HighWeight = GeoEngine.PathHighWeight;
    const float DiagonalWeight = GeoEngine.PathDiagonalWeight;

    sealed class Node
    {
        public int X, Y, Z;
        public byte Nswe;
        public float Cost = -1000f; // CellNode.java:29: -1000 = unused slot marker
        public Node? Parent;
        public Node? Next;
    }

    readonly GeoEngine _geo;
    readonly DoorTable? _doors;
    readonly int _ox, _oy, _oz, _tx, _ty, _tz;
    readonly int _sgx, _sgy, _tgx, _tgy, _gtz;
    readonly int _mapSize, _baseX, _baseY;
    readonly int _maxNodes;

    readonly Dictionary<(int X, int Y), Node> _nodes = [];
    Node? _current;
    Node? _found;

    List<(int X, int Y)>? _cells;
    int _smoothIndex;
    int _anchorX, _anchorY, _anchorZ;

    Status _status = Status.Running;

    internal GeoPathSearch(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz, int? maxNodes = null, DoorTable? doors = null)
    {
        ArgumentNullException.ThrowIfNull(geo);
        _geo = geo;
        _ox = ox;
        _oy = oy;
        _oz = oz;
        _tx = tx;
        _ty = ty;
        _tz = tz;
        _maxNodes = maxNodes ?? GeoEngine.PathMaxNodes;
        _sgx = GeoEngine.GeoX(ox);
        _sgy = GeoEngine.GeoY(oy);
        _tgx = GeoEngine.GeoX(tx);
        _tgy = GeoEngine.GeoY(ty);
        _gtz = geo.GetHeight(tx, ty, tz);

        // Mobius CellPathFinding.java:103: buffer request 64 + 2*max(|dx|,|dy|); alloc (:200-230) picks the
        // smallest configured buffer that fits (Config.java:2543 PathFindBuffers 100;128;192;256;320;384;500).
        // The buffer is midpoint-centred (CellNodeBuffer.java:68-69) and nodes outside it do not exist
        // (getNode :200-230) — that clipping is part of the route semantics, so it is ported exactly.
        int wanted = 64 + 2 * Math.Max(Math.Abs(_sgx - _tgx), Math.Abs(_sgy - _tgy));
        _mapSize = GeoEngine.PathBufferSize(wanted);
        _baseX = _sgx + ((_tgx - _sgx - _mapSize) / 2);
        _baseY = _sgy + ((_tgy - _sgy - _mapSize) / 2);

        // Door-aware only where a closed door can matter: no closed door in the search box keeps the hot
        // neighbour expansion free of the door index.
        int minX = Math.Min(_sgx, _tgx) - GeoEngine.PathMargin, maxX = Math.Max(_sgx, _tgx) + GeoEngine.PathMargin;
        int minY = Math.Min(_sgy, _tgy) - GeoEngine.PathMargin, maxY = Math.Max(_sgy, _tgy) + GeoEngine.PathMargin;
        _doors = doors != null &&
                 doors.AnyClosedIn(minX * GeoEngine.CellSize, minY * GeoEngine.CellSize,
                     maxX * GeoEngine.CellSize, maxY * GeoEngine.CellSize)
            ? doors
            : null;

        int gz = geo.GetHeight(ox, oy, oz);
        // A request wider than the biggest buffer (> 500 geo cells between start and target) centres the window on
        // the midpoint, so the start cell falls outside it and has no node: there is no route (Mobius gets no buffer
        // for it at all). Dereferencing the missing start node threw NullReferenceException in npc.paths every tick.
        _current = GetNode(_sgx, _sgy, gz);
        if (_current == null)
        {
            _status = Status.NoRoute;
            return;
        }
        _current.Cost = GetCost(_sgx, _sgy, gz, HighWeight); // CellNodeBuffer.java:72: start priced High
    }

    public Status Current => _status;

    /// <summary>Expansions done so far, for telemetry and for tests that assert the work is spread over ticks.</summary>
    public int Expansions { get; private set; }

    /// <summary>Straight-leg cells the smoothing has walked so far, across all steps.</summary>
    public int SmoothingCellsWalked { get; private set; }

    /// <summary>Advance the search by at most <paramref name="maxExpansions"/> expanded nodes (Mobius iterations).</summary>
    public Status Step(int maxExpansions)
    {
        if (_status != Status.Running || maxExpansions <= 0)
            return _status;

        int spent = 0;
        while (true)
        {
            if (_current == null)
            {
                _status = Status.NoRoute;
                return _status;
            }

            if (Expansions >= _maxNodes)
            {
                _status = Status.Exhausted;
                return _status;
            }

            if (spent >= maxExpansions)
                return _status;

            // CellNodeBuffer.java:73-77: found when on the target cell (Z within 64) — checked before expanding.
            if (_current.X == _tgx && _current.Y == _tgy && Math.Abs(_current.Z - _gtz) < 64)
            {
                _found = _current;
                _status = Status.Found;
                return _status;
            }

            GetNeighbors();
            spent++;
            Expansions++;

            if (_current.Next == null)
            {
                _status = Status.NoRoute; // CellNodeBuffer.java:80-83
                return _status;
            }

            _current = _current.Next;
        }
    }

    /// <summary>Raw search cells (start..target inclusive, world coords) before LOS smoothing; null unless found.</summary>
    internal List<(int X, int Y, int Z)>? RawCells()
    {
        if (_status != Status.Found || _found == null)
            return null;
        _cells ??= ReconstructCells();
        var result = new List<(int X, int Y, int Z)>(_cells.Count);
        // Raw cells are cell centres with the node Z — exactly Mobius NodeLoc.getX/getY/getZ
        // (NodeLoc.java:78-94). The exact origin/target points are BuildPath smoothing legs, not raw cells.
        foreach (var c in _cells)
            result.Add((GeoEngine.WorldX(c.X), GeoEngine.WorldY(c.Y), _zAt[c]));

        return result;
    }

    readonly Dictionary<(int X, int Y), int> _zAt = [];

    /// <summary>
    /// Appends the found route's straight walkable legs to <paramref name="appendTo"/>, staying inside
    /// <paramref name="maxCellsWalked"/> probe cells for this call. Returns true when the route is complete, false when the
    /// caller must resume.
    ///
    /// The farthest cell the slice can afford is picked once per call (arithmetic only, no raycast), so the raycasts land
    /// where they collapse the most route and the call never overruns its slice. A leg that cannot afford any probe falls
    /// back to the adjacent A* cell (walkable by construction) and ends the call: the anchor strictly advances, so a
    /// resuming caller — the <c>npc.paths</c> stage or <see cref="BuildPath"/> — never spins.
    /// </summary>
    public bool TrySmooth(int maxCellsWalked, List<(int X, int Y, int Z)> appendTo)
    {
        ArgumentNullException.ThrowIfNull(appendTo);
        if (_status != Status.Found)
            return false;

        _cells ??= ReconstructCells();
        if (_smoothIndex == 0)
        {
            _anchorX = _ox;
            _anchorY = _oy;
            _anchorZ = _oz;
        }

        int budget = Math.Max(0, maxCellsWalked);
        int last = _cells.Count - 1;

        // Farthest cell this slice can reach from the call's anchor. Scanning down is arithmetic only, so it costs
        // nothing from the probe budget.
        int cap = last;
        while (cap > _smoothIndex + 1 && ProbeCost(_anchorX, _anchorY, cap) > budget)
            cap--;

        while (_smoothIndex < last)
        {
            int best = _smoothIndex + 1;
            int probed = 0;
            for (int j = cap; j > _smoothIndex + 1; j--)
            {
                int cost = ProbeCost(_anchorX, _anchorY, j);
                if (cost > budget)
                    break;

                budget -= cost;
                probed++;
                SmoothingCellsWalked += cost;
                var (jx, jy) = Pt(_cells[j], j == last);
                _geo.MoveCheck(_anchorX, _anchorY, _anchorZ, jx, jy, _zAt[_cells[j]], out bool blocked, _doors);
                if (!blocked)
                {
                    best = j;
                    break;
                }
            }

            var (wx, wy) = Pt(_cells[best], best == last);
            int wz = _zAt[_cells[best]];
            appendTo.Add((wx, wy, wz));
            _anchorX = wx;
            _anchorY = wy;
            _anchorZ = wz;
            _smoothIndex = best;

            if (probed == 0 && _smoothIndex < last)
            {
                // No probe fit in the slice: the adjacent A* cell carried the leg. Resume from there, never spin.
                return false;
            }
        }

        if (appendTo.Count == 0)
            appendTo.Add((_tx, _ty, _zAt[(_tgx, _tgy)]));
        return true;
    }

    /// <summary>One-shot convenience for callers that can afford a whole route on one thread.</summary>
    public List<(int X, int Y, int Z)>? BuildPath()
    {
        if (_status != Status.Found)
            return null;
        var result = new List<(int X, int Y, int Z)>();
        while (!TrySmooth(int.MaxValue, result))
        {
        }

        return result;
    }

    List<(int X, int Y)> ReconstructCells()
    {
        var cells = new List<(int X, int Y)>();
        for (Node? n = _found; n != null; n = n.Parent)
        {
            cells.Add((n.X, n.Y));
            _zAt[(n.X, n.Y)] = n.Z;
            if (n.Parent == null)
                break;
        }

        cells.Reverse();
        return cells;
    }

    /// <summary>Cells a straight <see cref="GeoEngine.MoveCheck"/> from the anchor to <paramref name="index"/> walks.</summary>
    int ProbeCost(int anchorX, int anchorY, int index)
    {
        var (x, y) = Pt(_cells![index], index == _cells.Count - 1);
        return Math.Max(Math.Abs(GeoEngine.GeoX(x) - GeoEngine.GeoX(anchorX)),
            Math.Abs(GeoEngine.GeoY(y) - GeoEngine.GeoY(anchorY))) + 1;
    }

    (int, int) Pt((int X, int Y) c, bool last) => last ? (_tx, _ty) : (GeoEngine.WorldX(c.X), GeoEngine.WorldY(c.Y));

    // ---------- Mobius CellNodeBuffer port ----------

    Node? GetNode(int x, int y, int z)
    {
        // CellNodeBuffer.java:200-230: outside the buffer window there is no node.
        int aX = x - _baseX, aY = y - _baseY;
        if (aX < 0 || aX >= _mapSize || aY < 0 || aY >= _mapSize)
            return null;
        if (_nodes.TryGetValue((x, y), out var node))
            return node;
        node = new Node
        {
            X = x,
            Y = y,
            Z = _geo.GetHeight(GeoEngine.WorldX(x), GeoEngine.WorldY(y), z),
            Nswe = _geo.CellNsweAt(x, y, z),
        };
        _nodes[(x, y)] = node;
        return node;
    }

    static bool CanGo(Node n, byte dir) => (n.Nswe & dir) == dir;

    void GetNeighbors()
    {
        var cur = _current!;
        if (cur.Nswe == 0)
            return; // canGoNone (NodeLoc.java:70-73)

        Node? nE = null, nS = null, nW = null, nN = null;
        if (CanGo(cur, GeoEngine.East)) nE = AddNode(cur.X + 1, cur.Y, cur.Z, false);
        if (CanGo(cur, GeoEngine.South)) nS = AddNode(cur.X, cur.Y + 1, cur.Z, false);
        if (CanGo(cur, GeoEngine.West)) nW = AddNode(cur.X - 1, cur.Y, cur.Z, false);
        if (CanGo(cur, GeoEngine.North)) nN = AddNode(cur.X, cur.Y - 1, cur.Z, false);

        // Mobius diagonal rule (CellNodeBuffer.java:155-185), ADVANCED_DIAGONAL_STRATEGY=true
        // (Config.java:2548): both orthogonal neighbours exist and cross-open. NOT the shared
        // AntiCornerCut (that is MoveCheck/LOS :97) — Mobius A* differs here, see GeoPathParityTests.
        if (nE != null && nS != null && CanGo(nE, GeoEngine.South) && CanGo(nS, GeoEngine.East))
            AddNode(cur.X + 1, cur.Y + 1, cur.Z, true);
        if (nS != null && nW != null && CanGo(nW, GeoEngine.South) && CanGo(nS, GeoEngine.West))
            AddNode(cur.X - 1, cur.Y + 1, cur.Z, true);
        if (nN != null && nE != null && CanGo(nE, GeoEngine.North) && CanGo(nN, GeoEngine.East))
            AddNode(cur.X + 1, cur.Y - 1, cur.Z, true);
        if (nN != null && nW != null && CanGo(nW, GeoEngine.North) && CanGo(nN, GeoEngine.West))
            AddNode(cur.X - 1, cur.Y - 1, cur.Z, true);
    }

    Node? AddNode(int x, int y, int z, bool diagonal)
    {
        var nn = GetNode(x, y, z);
        if (nn == null)
            return null;
        if (nn.Cost >= 0)
            return nn; // CellNodeBuffer.java:254-257: created nodes are never relaxed

        var cur = _current!;
        if (_doors != null && _doors.Blocks(GeoEngine.WorldX(cur.X), GeoEngine.WorldY(cur.Y), cur.Z,
                GeoEngine.WorldX(x), GeoEngine.WorldY(y), nn.Z))
            return null;

        int geoZ = nn.Z;
        int stepZ = Math.Abs(geoZ - cur.Z);
        float w = diagonal ? DiagonalWeight : LowWeight;
        if (nn.Nswe != GeoEngine.All || stepZ > 16)
            w = HighWeight;
        else if (IsHighWeight(x + 1, y, geoZ) || IsHighWeight(x - 1, y, geoZ)
                 || IsHighWeight(x, y + 1, geoZ) || IsHighWeight(x, y - 1, geoZ))
            w = MediumWeight;

        nn.Parent = cur;
        nn.Cost = GetCost(x, y, geoZ, w);

        // CellNodeBuffer.java:289-308: insert into the open chain after _current, first node costlier than nn.
        var node = cur;
        int count = 0;
        while (node.Next != null && count < _maxNodes * 4)
        {
            count++;
            if (node.Next.Cost > nn.Cost)
            {
                nn.Next = node.Next;
                break;
            }

            node = node.Next;
        }

        node.Next = nn;
        return nn;
    }

    bool IsHighWeight(int x, int y, int z)
    {
        // CellNodeBuffer.java:310-314
        var n = GetNode(x, y, z);
        return n == null || n.Nswe != GeoEngine.All || Math.Abs(n.Z - z) > 16;
    }

    float GetCost(int x, int y, int z, float weight)
    {
        // CellNodeBuffer.java:317-334
        int dX = x - _tgx, dY = y - _tgy, dZ = z - _gtz;
        double r = Math.Sqrt(dX * dX + dY * dY + dZ * dZ / 256.0);
        if (r > weight)
            r += weight;
        return (float)r;
    }
}

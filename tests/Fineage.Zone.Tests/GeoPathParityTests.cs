using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1284: the A* search (<see cref="GeoEngine.FindPath"/> raw cells, before LOS smoothing) must match Mobius
/// <c>CellNodeBuffer.findPath</c> (e4b90cdf) cell for cell on a fixed hall pair set: priority is the Mobius
/// <c>getCost</c> (CellNodeBuffer.java:317-334) — Euclidean-to-target incl. ΔZ/16, plus the step weight
/// (Low 0.5 / Diagonal 0.707 / Medium 2 / High 3, Config.java:2544-2549) — inserted into the open chain after
/// <c>_current</c>; neighbours are NSWE-gated single steps with the Mobius diagonal rule
/// (getNeighbors :129-190: both orthogonal neighbours exist and cross-open); no ΔZ ban, ΔZ only weights
/// (stepZ &gt; 16 → High, :260-265). The reference below is a direct port of that search (no doors: hall pairs carry
/// none; buffer window = Mobius midpoint ± size/2 per CellPathFinding.java:103/:200-230).
/// </summary>
public sealed class GeoPathParityTests
{
    // ---------- synthetic maps (region 20_18 starts at world (0,0); cells are 16 units) ----------

    static GeoEngine BlockGeo(int bx, int by, Func<int, int, (short H, byte Nswe)> cell, short flat = 96)
    {
        var region = GeoEngine.Region.Flat1(flat);
        region.SetComplexBlock(bx, by, cell);
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, region);
        return geo;
    }

    [Fact]
    public void Step_higher_than_48_is_walkable_when_NSWE_open()
    {
        // Mobius has no ΔZ ban: a 200-high step with full NSWE is a legal (High-weight) step.
        var geo = BlockGeo(1, 0, (cx, cy) => cx < 4 ? ((short)96, GeoEngine.All) : ((short)296, GeoEngine.All));
        var path = geo.FindPath(8, 40, 96, 200, 40, 296);
        Assert.NotNull(path);
        Assert.Equal((200, 40, 296), path![^1]);
    }

    [Fact]
    public void Flat_detour_beats_equal_length_climb_by_weight()
    {
        // Wide ledge gx 12..19 × gy 2..5 at +200 (blocks (1,0)+(2,0)): crossing it costs 8 High-weight steps
        // (stepZ 200 > 16, CellNodeBuffer.java:263); going around the flat end is longer in cells but Low-weight.
        // Mobius cost must pick the flat detour (raw A* cells, pre-smoothing: smoothing may still leg over the
        // ledge corner, that is MoveCheck's business, not the search's).
        var region = GeoEngine.Region.Flat1(96);
        region.SetComplexBlock(1, 0, (cx, cy) => cx >= 4 && cy >= 2 && cy <= 5 ? ((short)296, GeoEngine.All) : ((short)96, GeoEngine.All));
        region.SetComplexBlock(2, 0, (_, cy) => cy >= 2 && cy <= 5 ? ((short)296, GeoEngine.All) : ((short)96, GeoEngine.All));
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, region);
        var cells = FineageRawCells(geo, 8, 56, 96, 400, 56, 96);
        Assert.NotNull(cells);
        Assert.DoesNotContain(296, cells!.Select(c => c.Z));
        // And the Mobius oracle agrees on this synthetic.
        Assert.Equal(MobiusFindPathCells(geo, 8, 56, 96, 400, 56, 96), cells);
    }

    // ---------- Mobius reference port (oracle) ----------

    sealed class RefNode
    {
        public int X, Y, Z;
        public byte Nswe;
        public float Cost = -1000f; // CellNode.java:29 (-1000 = unused)
        public RefNode? Parent;
        public RefNode? Next;
    }

    /// <summary>Cell window of Mobius CellPathFinding alloc: 64 + 2*max(|dx|,|dy|) cells, midpoint-centred.</summary>
    static int OracleMapSize(int gx, int gy, int tx, int ty) =>
        64 + 2 * Math.Max(Math.Abs(gx - tx), Math.Abs(gy - ty));

    static (int X, int Y, int Z)? OracleNodeZ(GeoEngine geo, int gx, int gy, int tzHint, out bool has)
    {
        has = geo.CellAt(gx, gy, tzHint, out int h, out _);
        return has ? (GeoEngine.WorldX(gx), GeoEngine.WorldY(gy), h) : null;
    }

    static byte OracleNswe(GeoEngine geo, int gx, int gy, int z)
    {
        geo.CellAt(gx, gy, z, out _, out byte n);
        return n;
    }

    static int OracleNearestZ(GeoEngine geo, int gx, int gy, int z) =>
        geo.GetHeight(GeoEngine.WorldX(gx), GeoEngine.WorldY(gy), z);

    static bool OracleHasGeo(GeoEngine geo, int gx, int gy) =>
        geo.HasGeo(GeoEngine.WorldX(gx), GeoEngine.WorldY(gy));

    /// <summary>
    /// Direct port of Mobius <c>CellNodeBuffer.findPath</c> + <c>getNeighbors</c> + <c>addNode</c> + <c>getCost</c>
    /// (CellNodeBuffer.java:64-334), <c>NodeLoc.set</c> (NodeLoc.java:36-45), weights from Config.java:2544-2549.
    /// Returns the raw cell path (start..target inclusive) or null. No doors (oracle pairs carry none).
    /// </summary>
    static List<(int X, int Y, int Z)>? MobiusFindPathCells(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz)
    {
        const float Low = 0.5f, Medium = 2f, High = 3f, Diag = 0.707f; // Config.java:2544-2549
        int gx = GeoEngine.GeoX(ox), gy = GeoEngine.GeoY(oy);
        int gtx = GeoEngine.GeoX(tx), gty = GeoEngine.GeoY(ty);
        if (!OracleHasGeo(geo, gx, gy) || !OracleHasGeo(geo, gtx, gty))
            return null;
        int gz = OracleNearestZ(geo, gx, gy, oz);
        int gtz = OracleNearestZ(geo, gtx, gty, tz);
        int mapSize = OracleMapSize(gx, gy, gtx, gty);
        int baseX = gx + ((gtx - gx - mapSize) / 2); // Java truncating division, matches CellNodeBuffer.java:68
        int baseY = gy + ((gty - gy - mapSize) / 2);
        var nodes = new Dictionary<(int, int), RefNode>();

        RefNode? GetNode(int x, int y, int z)
        {
            int aX = x - baseX, aY = y - baseY;
            if (aX < 0 || aX >= mapSize || aY < 0 || aY >= mapSize)
                return null;
            if (!nodes.TryGetValue((x, y), out var n))
            {
                n = new RefNode { X = x, Y = y, Z = OracleNearestZ(geo, x, y, z), Nswe = OracleNswe(geo, x, y, z) };
                nodes[(x, y)] = n;
            }

            return n;
        }

        bool CanGo(RefNode n, byte dir) => (n.Nswe & dir) == dir;

        float GetCost(int x, int y, int z, float weight)
        {
            int dX = x - gtx, dY = y - gty, dZ = z - gtz;
            double r = Math.Sqrt(dX * dX + dY * dY + dZ * dZ / 256.0);
            if (r > weight)
                r += weight;
            return (float)r;
        }

        bool IsHighWeight(int x, int y, int z)
        {
            var n = GetNode(x, y, z);
            return n == null || n.Nswe != GeoEngine.All || Math.Abs(n.Z - z) > 16;
        }

        RefNode current = GetNode(gx, gy, gz)!;
        current.Cost = GetCost(gx, gy, gz, High);

        RefNode? AddNode(int x, int y, int z, bool diagonal)
        {
            var nn = GetNode(x, y, z);
            if (nn == null)
                return null;
            if (nn.Cost >= 0)
                return nn;
            int geoZ = nn.Z;
            int stepZ = Math.Abs(geoZ - current.Z);
            float w = diagonal ? Diag : Low;
            if (nn.Nswe != GeoEngine.All || stepZ > 16)
                w = High;
            else if (IsHighWeight(x + 1, y, geoZ) || IsHighWeight(x - 1, y, geoZ)
                     || IsHighWeight(x, y + 1, geoZ) || IsHighWeight(x, y - 1, geoZ))
                w = Medium;
            nn.Parent = current;
            nn.Cost = GetCost(x, y, geoZ, w);
            var node = current;
            int count = 0;
            while (node.Next != null && count < 3500 * 4)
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

        RefNode? found = null;
        for (int iter = 0; iter < 3500; iter++)
        {
            if (current.X == gtx && current.Y == gty && Math.Abs(current.Z - gtz) < 64)
            {
                found = current;
                break;
            }

            // getNeighbors (CellNodeBuffer.java:129-190)
            if (current.Nswe != 0)
            {
                RefNode? nE = null, nS = null, nW = null, nN = null;
                if (CanGo(current, GeoEngine.East)) nE = AddNode(current.X + 1, current.Y, current.Z, false);
                if (CanGo(current, GeoEngine.South)) nS = AddNode(current.X, current.Y + 1, current.Z, false);
                if (CanGo(current, GeoEngine.West)) nW = AddNode(current.X - 1, current.Y, current.Z, false);
                if (CanGo(current, GeoEngine.North)) nN = AddNode(current.X, current.Y - 1, current.Z, false);
                if (nE != null && nS != null && CanGo(nE, GeoEngine.South) && CanGo(nS, GeoEngine.East))
                    AddNode(current.X + 1, current.Y + 1, current.Z, true);
                if (nS != null && nW != null && CanGo(nW, GeoEngine.South) && CanGo(nS, GeoEngine.West))
                    AddNode(current.X - 1, current.Y + 1, current.Z, true);
                if (nN != null && nE != null && CanGo(nE, GeoEngine.North) && CanGo(nN, GeoEngine.East))
                    AddNode(current.X + 1, current.Y - 1, current.Z, true);
                if (nN != null && nW != null && CanGo(nW, GeoEngine.North) && CanGo(nN, GeoEngine.West))
                    AddNode(current.X - 1, current.Y - 1, current.Z, true);
            }

            if (current.Next == null)
                break;
            current = current.Next;
        }

        if (found == null)
            return null;
        var cells = new List<(int X, int Y, int Z)>();
        for (RefNode? n = found; n != null; n = n.Parent)
            cells.Add((GeoEngine.WorldX(n.X), GeoEngine.WorldY(n.Y), n.Z));
        cells.Reverse();
        return cells;
    }

    /// <summary>Raw A* cells of the Fineage search (pre-smoothing), start..target inclusive.</summary>
    static List<(int X, int Y, int Z)>? FineageRawCells(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz)
    {
        var search = geo.BeginPath(ox, oy, oz, tx, ty, tz);
        while (search.Step(int.MaxValue) == GeoPathSearch.Status.Running)
        {
        }

        return search.Current == GeoPathSearch.Status.Found ? search.RawCells() : null;
    }

    // ---------- real hall pairs (fixed set, seed 1284) ----------

    static GeoEngine? LoadHallGeo()
    {
        string? dir = FindGeoDir();
        if (dir == null || !File.Exists(Path.Combine(dir, "17_25.l2j")))
            return null; // geodata is not committed; local optional check
        return GeoEngine.LoadDirectory(dir);
    }

    static string? FindGeoDir()
    {
        string? env = Environment.GetEnvironmentVariable("FINEAGE_GEODATA_DIR");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
            return env;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            string p = Path.Combine(d.FullName, "data", "geodata");
            if (Directory.Exists(p))
                return p;
            d = d.Parent;
        }

        return null;
    }

    static List<(int X, int Y, int Z)> HallFloorCells(GeoEngine geo)
    {
        var cells = new List<(int, int, int)>();
        for (int gx = GeoEngine.GeoX(-71700); gx <= GeoEngine.GeoX(-70900); gx++)
            for (int gy = GeoEngine.GeoY(257900); gy <= GeoEngine.GeoY(259100); gy++)
            {
                int wx = GeoEngine.WorldX(gx), wy = GeoEngine.WorldY(gy);
                if (geo.HasGeo(wx, wy) && geo.GetHeight(wx, wy, -3148) == -3104)
                    cells.Add((wx, wy, -3104));
            }

        return cells;
    }

    static List<(int X, int Y, int Z)> HallTopCells(GeoEngine geo)
    {
        var cells = new List<(int, int, int)>();
        for (int gx = GeoEngine.GeoX(-71700); gx <= GeoEngine.GeoX(-70900); gx++)
            for (int gy = GeoEngine.GeoY(257900); gy <= GeoEngine.GeoY(259100); gy++)
            {
                int wx = GeoEngine.WorldX(gx), wy = GeoEngine.WorldY(gy);
                if (geo.HasGeo(wx, wy) && geo.GetHeight(wx, wy, -2520) == -2520)
                    cells.Add((wx, wy, -2520));
            }

        return cells;
    }

    [Fact]
    public void Hall_pairs_match_Mobius_findPath()
    {
        var geo = LoadHallGeo();
        if (geo == null)
            return; // geodata is not committed; local optional check

        var floor = HallFloorCells(geo);
        var top = HallTopCells(geo);
        Assert.NotEmpty(floor);
        Assert.NotEmpty(top);

        // Fixed pair set (seed 1284): floor->floor and floor->top across the hall platform.
        var rng = new Random(1284);
        var pairs = new List<(int Ox, int Oy, int Oz, int Tx, int Ty, int Tz)>(240);
        for (int i = 0; i < 240; i++)
        {
            var o = floor[rng.Next(floor.Count)];
            var t = i % 3 == 0 ? top[rng.Next(top.Count)] : floor[rng.Next(floor.Count)];
            pairs.Add((o.X, o.Y, o.Z, t.X, t.Y, t.Z));
        }

        int divergences = 0;
        foreach (var p in pairs)
        {
            var expected = MobiusFindPathCells(geo, p.Ox, p.Oy, p.Oz, p.Tx, p.Ty, p.Tz);
            var actual = FineageRawCells(geo, p.Ox, p.Oy, p.Oz, p.Tx, p.Ty, p.Tz);
            if (!CellsEqual(expected, actual))
                divergences++;
        }

        Assert.Equal(0, divergences);
    }

    static bool CellsEqual(List<(int X, int Y, int Z)>? a, List<(int X, int Y, int Z)>? b)
    {
        if ((a == null) != (b == null))
            return false;
        if (a == null)
            return true;
        return a.SequenceEqual(b!);
    }

    [Fact]
    public void Gremlin_homes_reach_platform_top_exactly_as_Mobius()
    {
        var geo = LoadHallGeo();
        if (geo == null)
            return; // geodata is not committed; local optional check

        // Mobius fixed rows for the hall gremlins (data/spawns/training_hall_gremlins.json, npcId 18342, z=-3148).
        (int X, int Y, int Z)[] homes =
        [
            (-71156, 258327, -3148), (-71244, 258800, -3148), (-71415, 258826, -3148),
            (-70895, 258364, -3148), (-71548, 258068, -3148), (-71191, 258133, -3148),
            (-71558, 258632, -3148), (-71389, 258656, -3148), (-71156, 258637, -3148),
            (-71292, 258524, -3148),
        ];
        var top = HallTopCells(geo);
        Assert.NotEmpty(top);

        // Every home -> every top cell: Fineage must agree with the Mobius oracle on existence.
        // (#1272 BFS found no stair to -2520; with the ΔZ ban gone the search may still find none — parity decides.)
        int mobiusReachable = 0, fineageReachable = 0;
        foreach (var h in homes)
        {
            int hz = geo.GetHeight(h.X, h.Y, h.Z);
            foreach (var t in top)
            {
                var expected = MobiusFindPathCells(geo, h.X, h.Y, hz, t.X, t.Y, t.Z);
                var actual = FineageRawCells(geo, h.X, h.Y, hz, t.X, t.Y, t.Z);
                Assert.Equal(expected != null, actual != null);
                if (expected != null)
                    mobiusReachable++;
                if (actual != null)
                    fineageReachable++;
            }
        }

        // Recorded for the report; parity is the assertion above.
        Assert.Equal(mobiusReachable, fineageReachable);
    }
}

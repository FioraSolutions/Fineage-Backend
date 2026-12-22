using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1282: <see cref="GeoEngine.MoveCheck"/> must match Mobius <c>GeoEngine.getValidLocation</c> (:431) /
/// <c>canMoveToTarget</c> (:487) at the pinned commit: axis-major <c>LinePointIterator</c>, NSWE-only gating on the
/// outgoing cell (<c>checkNearestNsweAntiCornerCut</c> :97, NW branch corrected per the commented original),
/// chained <c>getNearestZ</c>, Mobius CT0 destination XY + path Z when floor hints disagree, no climb gate. The reference implementation
/// below is a direct port of that Mobius pair (doors/fences omitted: the synthetic maps and hall lines carry none),
/// used as the oracle for both the synthetic cases and the fixed 4650-line hall set.
/// </summary>
public sealed class GeoMoveCheckParityTests
{
    // ---------- synthetic maps (region 20_18 starts at world (0,0); cells are 16 units) ----------

    static GeoEngine FlatGeo(short height = 96)
    {
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, GeoEngine.Region.Flat1(height));
        return geo;
    }

    /// <summary>Flat map with one complex block: cells (bx*8+cx, by*8+cy) replaced by <paramref name="cell"/>.</summary>
    static GeoEngine BlockGeo(int bx, int by, Func<int, int, (short H, byte Nswe)> cell, short flat = 96)
    {
        var region = GeoEngine.Region.Flat1(flat);
        region.SetComplexBlock(bx, by, cell);
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, region);
        return geo;
    }

    [Fact]
    public void Steep_climb_without_wall_is_allowed_like_Mobius()
    {
        // One-cell-wide step up of 200 (>> old MaxClimb 48) with full NSWE: Mobius lets it through (NSWE only).
        var geo = BlockGeo(1, 0, (cx, cy) => cx < 4 ? ((short)96, GeoEngine.All) : ((short)296, GeoEngine.All));
        var (x, y, z) = geo.MoveCheck(8, 40, 96, 200, 40, 96, out bool blocked);
        Assert.False(blocked);
        Assert.Equal((200, 40, 296), (x, y, z));
    }

    /// <summary>Region where block (0,0) is multilayer: cell (1,0) has layers 96/296, every other cell one layer 96.</summary>
    static GeoEngine MultiGeo()
    {
        static short PackL2j(int h) => (short)(((h << 1) & 0xFFF0) | (GeoEngine.All & 0x0F));

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        for (int bx = 0; bx < 256; bx++)
            for (int by = 0; by < 256; by++)
            {
                if (bx == 0 && by == 0)
                {
                    bw.Write((byte)2); // multilayer
                    for (int cell = 0; cell < 64; cell++)
                    {
                        if (cell == 8) // (cx,cy)=(1,0): ((1<<3)+0)
                        {
                            bw.Write((byte)2);
                            bw.Write(PackL2j(96));
                            bw.Write(PackL2j(296));
                        }
                        else
                        {
                            bw.Write((byte)1);
                            bw.Write(PackL2j(96));
                        }
                    }
                }
                else
                {
                    bw.Write((byte)0); // flat
                    bw.Write((short)96);
                }
            }

        var geo = new GeoEngine();
        geo.SetRegion(20, 18, GeoEngine.Region.ParseL2j(ms.ToArray()));
        return geo;
    }

    [Fact]
    public void Multilayer_dest_floor_hint_arrives_on_path_z_not_origin()
    {
        // Dest cell (1,0) is multilayer (96/296) and tz=296, so nearestToZ=296; the chain stays on prevZ=96.
        // Mobius CT0 checkMove still reaches destination XY at path Z (not legacy GeoData's origin rewind).
        var geo = MultiGeo();
        var (x, y, z) = geo.MoveCheck(8, 8, 96, 24, 8, 296, out bool blocked);
        Assert.False(blocked);
        Assert.Equal((24, 8, 96), (x, y, z));
    }

    [Fact]
    public void Diagonal_wall_on_prev_cell_blocks_even_when_orthogonal_neighbours_open()
    {
        // Prev cell (geo 0,0) opens only EAST; the SE step needs SOUTH|EAST on it in Mobius
        // (computeNswe on the outgoing cell). The two orthogonal neighbours are fully open.
        var geo = BlockGeo(0, 0, (cx, cy) => (cx, cy) == (0, 0) ? ((short)96, GeoEngine.East) : ((short)96, GeoEngine.All));
        var (x, y, z) = geo.MoveCheck(8, 8, 96, 200, 200, 96, out bool blocked);
        Assert.True(blocked);
        Assert.Equal((8, 8, 96), (x, y, z));
    }

    [Fact]
    public void Anti_corner_cut_blocks_when_side_neighbour_wall()
    {
        // 2x2 corner: prev (0,0) fully open, diagonal (1,1) open, but (1,0) has no NORTH exit and (0,1) no EAST exit:
        // Mobius anti-corner-cut refuses the SE step from (0,0) even though (0,0) itself is open SE.
        var geo = BlockGeo(0, 0, (cx, cy) => (cx, cy) switch
        {
            (1, 0) => ((short)96, (byte)(GeoEngine.All & ~GeoEngine.North)),
            (0, 1) => ((short)96, (byte)(GeoEngine.All & ~GeoEngine.East)),
            _ => ((short)96, GeoEngine.All),
        });
        var (x, y, z) = geo.MoveCheck(8, 8, 96, 56, 56, 96, out bool blocked);
        Assert.True(blocked);
        Assert.Equal((8, 8, 96), (x, y, z));
    }

    [Fact]
    public void North_west_step_uses_corrected_anti_corner_neighbour()
    {
        // Mobius :109 has a reconstruction typo (checks (geoX,geoY-1) twice); the commented original above it
        // checks (geoX-1,geoY). Port the corrected form (#1282 variant A, same as LOS AntiCornerCut).
        // Wall the corrected west neighbour (gx-1,gy) NORTH exit: the NW step from (1,1) must be refused.
        // With the typo the check would read (gx,gy-1) instead and let it through.
        var geo = BlockGeo(0, 0, (cx, cy) => (cx, cy) switch
        {
            (0, 1) => ((short)96, (byte)(GeoEngine.All & ~GeoEngine.North)),
            _ => ((short)96, GeoEngine.All),
        });
        // Origin cell (1,1) -> dest cell (0,0): pure NW diagonal neighbours are (1,0) and (0,1).
        var (x, y, z) = geo.MoveCheck(24, 24, 96, 8, 8, 96, out bool blocked);
        Assert.True(blocked);
        Assert.Equal((24, 24, 96), (x, y, z));
    }

    [Fact]
    public void Missing_geo_cells_are_open_like_NullRegion()
    {
        // No region at origin cell, region present at dest: Mobius NullRegion passes everything and the final
        // gate is skipped (hasGeoPos false) -> dest reached at nearestToZ.
        var geo = FlatGeo();
        var (x, y, z) = geo.MoveCheck(-100, 40, 96, 40, 40, 96, out bool blocked);
        Assert.False(blocked);
        Assert.Equal((40, 40, 96), (x, y, z));
    }

    [Fact]
    public void Same_cell_move_snaps_to_nearest_layer()
    {
        var geo = FlatGeo(96);
        var (x, y, z) = geo.MoveCheck(40, 40, -5000, 44, 44, -5000, out bool blocked);
        Assert.False(blocked);
        Assert.Equal((44, 44, 96), (x, y, z));
    }

    // ---------- Mobius reference port (oracle) ----------

    /// <summary>Direct port of Mobius <c>canMoveToTarget</c> + <c>getValidLocation</c> (no doors/fences).</summary>
    static (int X, int Y, int Z, bool Blocked) MobiusValid(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz)
    {
        int gx = GeoEngine.GeoX(ox), gy = GeoEngine.GeoY(oy);
        int nearestFromZ = geo.GetHeight(ox, oy, oz);
        int nearestToZ = geo.GetHeight(tx, ty, tz);
        var it = new LinePointIterator(gx, gy, GeoEngine.GeoX(tx), GeoEngine.GeoY(ty));
        it.Next();
        int prevX = it.X, prevY = it.Y, prevZ = nearestFromZ;
        while (it.Next())
        {
            int curX = it.X, curY = it.Y;
            int curZ = geo.GetHeight(GeoEngine.WorldX(curX), GeoEngine.WorldY(curY), prevZ);
            if (geo.HasGeo(GeoEngine.WorldX(prevX), GeoEngine.WorldY(prevY))
                && !AntiCornerCut(geo, prevX, prevY, prevZ, ComputeNswe(prevX, prevY, curX, curY)))
                return (GeoEngine.WorldX(prevX), GeoEngine.WorldY(prevY), prevZ, true);
            prevX = curX;
            prevY = curY;
            prevZ = curZ;
        }

        return geo.HasGeo(GeoEngine.WorldX(prevX), GeoEngine.WorldY(prevY)) && prevZ != nearestToZ
            ? (tx, ty, prevZ, false)
            : (tx, ty, nearestToZ, false);
    }

    static bool AntiCornerCut(GeoEngine geo, int gx, int gy, int z, byte nswe)
    {
        bool Check(int cx, int cy, byte dir)
        {
            geo.CellAt(cx, cy, z, out _, out byte n);
            return (n & dir) == dir;
        }

        bool ok = true;
        if ((nswe & (GeoEngine.North | GeoEngine.East)) == (GeoEngine.North | GeoEngine.East))
            ok = Check(gx, gy - 1, GeoEngine.East) && Check(gx + 1, gy, GeoEngine.North);
        if (ok && (nswe & (GeoEngine.North | GeoEngine.West)) == (GeoEngine.North | GeoEngine.West))
            ok = Check(gx, gy - 1, GeoEngine.West) && Check(gx - 1, gy, GeoEngine.North);
        if (ok && (nswe & (GeoEngine.South | GeoEngine.East)) == (GeoEngine.South | GeoEngine.East))
            ok = Check(gx, gy + 1, GeoEngine.East) && Check(gx + 1, gy, GeoEngine.South);
        if (ok && (nswe & (GeoEngine.South | GeoEngine.West)) == (GeoEngine.South | GeoEngine.West))
            ok = Check(gx, gy + 1, GeoEngine.West) && Check(gx - 1, gy, GeoEngine.South);
        return ok && Check(gx, gy, nswe);
    }

    static byte ComputeNswe(int lx, int ly, int x, int y)
    {
        byte n = 0;
        if (x > lx) n |= GeoEngine.East; else if (x < lx) n |= GeoEngine.West;
        if (y > ly) n |= GeoEngine.South; else if (y < ly) n |= GeoEngine.North;
        return n;
    }

    /// <summary>Mobius <c>LinePointIterator</c>: axis-major stepping, one axis per step.</summary>
    struct LinePointIterator
    {
        int _x, _y;
        readonly int _tx, _ty, _dx, _dy, _sx, _sy;
        int _error;
        bool _first;

        public LinePointIterator(int sx, int sy, int tx, int ty)
        {
            _x = sx;
            _y = sy;
            _tx = tx;
            _ty = ty;
            _dx = Math.Abs(tx - sx);
            _dy = Math.Abs(ty - sy);
            _sx = sx < tx ? 1 : -1;
            _sy = sy < ty ? 1 : -1;
            _error = _dx >= _dy ? _dx / 2 : _dy / 2;
            _first = true;
        }

        public readonly int X => _x;
        public readonly int Y => _y;

        public bool Next()
        {
            if (_first)
            {
                _first = false;
                return true;
            }

            if (_dx >= _dy)
            {
                if (_x == _tx)
                    return false;
                _x += _sx;
                _error += _dy;
                if (_error >= _dx)
                {
                    _y += _sy;
                    _error -= _dx;
                }

                return true;
            }

            if (_y == _ty)
                return false;
            _y += _sy;
            _error += _dx;
            if (_error >= _dy)
            {
                _x += _sx;
                _error -= _dy;
            }

            return true;
        }
    }

    // ---------- real hall lines (fixed set, seed 1272) ----------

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

    static List<(int X, int Y, int Z)> FloorCells(GeoEngine geo)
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

    static List<(int X, int Y, int Z)> TopCells(GeoEngine geo)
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
    public void Hall_lines_match_Mobius_reference_exactly()
    {
        var geo = LoadHallGeo();
        if (geo == null)
            return; // geodata is not committed; optional local check

        var floor = FloorCells(geo);
        var top = TopCells(geo);
        Assert.NotEmpty(floor);
        Assert.NotEmpty(top);

        // Fixed set (seed 1272): deterministic across runs, same construction as the #1272 probe.
        var rng = new Random(1272);
        var lines = new List<(int Ox, int Oy, int Oz, int Tx, int Ty, int Tz)>(4650);
        for (int i = 0; i < 4650; i++)
        {
            var o = floor[rng.Next(floor.Count)];
            var t = i % 2 == 0 ? top[rng.Next(top.Count)] : floor[rng.Next(floor.Count)];
            lines.Add((o.X, o.Y, o.Z, t.X, t.Y, t.Z));
        }

        int divergences = 0;
        foreach (var l in lines)
        {
            var expected = MobiusValid(geo, l.Ox, l.Oy, l.Oz, l.Tx, l.Ty, l.Tz);
            var (x, y, z) = geo.MoveCheck(l.Ox, l.Oy, l.Oz, l.Tx, l.Ty, l.Tz, out bool blocked);
            if ((x, y, z, blocked) != expected)
                divergences++;
        }

        Assert.Equal(0, divergences);
    }

    [Fact]
    public void Gremlin_homes_never_reach_platform_top()
    {
        var geo = LoadHallGeo();
        if (geo == null)
            return; // geodata is not committed; optional local check

        // Mobius fixed rows for the hall gremlins (data/spawns/training_hall_gremlins.json, npcId 18342, z=-3148).
        (int X, int Y, int Z)[] homes =
        [
            (-71156, 258327, -3148), (-71244, 258800, -3148), (-71415, 258826, -3148),
            (-70895, 258364, -3148), (-71548, 258068, -3148), (-71191, 258133, -3148),
            (-71558, 258632, -3148), (-71389, 258656, -3148), (-71156, 258637, -3148),
            (-71292, 258524, -3148),
        ];
        var top = TopCells(geo);
        Assert.NotEmpty(top);

        // Every straight line home -> platform top must refuse (blocked) or land below the top layer:
        // parity with Mobius must not open the climb.
        foreach (var h in homes)
        {
            int hz = geo.GetHeight(h.X, h.Y, h.Z);
            foreach (var t in top)
            {
                var (x, y, z) = geo.MoveCheck(h.X, h.Y, hz, t.X, t.Y, t.Z, out bool blocked);
                Assert.True(blocked || z < -2520, $"home {h} reached top {(x, y, z)} via {t}");
            }
        }
    }
}

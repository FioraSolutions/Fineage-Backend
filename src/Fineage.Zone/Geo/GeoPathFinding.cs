namespace Fineage.Zone.Geo;

/// <summary>
/// Mobius <c>CellPathFinding.findPath</c> (CellPathFinding.java:81-190): A* over 16-unit geo cells whose cost,
/// neighbours and heuristic are a 1:1 port of <c>CellNodeBuffer</c> (see <see cref="GeoPathSearch"/>), then
/// line-of-sight smoothing with <see cref="GeoEngine.MoveCheck"/> (postfilter, CellPathFinding.java:154-188)
/// so the route is a few straight waypoints (fed one by one as MoveToLocation). Returns null when there is no
/// geo or no route (caller falls back to MoveCheck truncation, like Mobius).
/// </summary>
public sealed partial class GeoEngine
{
    /// <summary>Expanded-node cap of one search: Mobius <c>CellNodeBuffer.MAX_ITERATIONS</c> (3500). A search that needs more
    /// gives up and the mover falls back to the truncated straight line, exactly like the original.
    /// </summary>
    public const int PathMaxNodes = 3500;
    public const int PathMargin = 96; // cells (~1.5k units) of detour probed for closed doors around the search box

    /// <summary>Mobius <c>PathFindBuffers</c> ladder (Config.java:2543); <c>CellPathFinding.alloc</c> picks the smallest that fits.</summary>
    static readonly int[] PathBufferLadder = [100, 128, 192, 256, 320, 384, 500];

    internal static int PathBufferSize(int wanted)
    {
        foreach (int size in PathBufferLadder)
        {
            if (size >= wanted)
                return size;
        }

        return PathBufferLadder[^1]; // larger requests overflow to a fresh max-size buffer (CellPathFinding.java:241-258)
    }

    // Mobius path weights, Config.java:2544-2549 defaults — the single source for the search port.
    public const float PathLowWeight = 0.5f;
    public const float PathMediumWeight = 2f;
    public const float PathHighWeight = 3f;
    public const float PathDiagonalWeight = 0.707f;

    /// <summary>Starts a resumable route search; <see cref="GeoPathSearch.Step"/> spends the caller's node budget.</summary>
    public GeoPathSearch BeginPath(int ox, int oy, int oz, int tx, int ty, int tz, int? maxNodes = null, DoorTable? doors = null) =>
        new(this, ox, oy, oz, tx, ty, tz, maxNodes, doors);

    public List<(int X, int Y, int Z)>? FindPath(int ox, int oy, int oz, int tx, int ty, int tz, DoorTable? doors = null)
    {
        if (!CellAt(GeoX(ox), GeoY(oy), oz, out _, out _) || !CellAt(GeoX(tx), GeoY(ty), tz, out _, out _))
            return null;

        var search = BeginPath(ox, oy, oz, tx, ty, tz, doors: doors);
        while (search.Step(int.MaxValue) == GeoPathSearch.Status.Running)
        {
        }

        return search.BuildPath();
    }

    /// <summary>NSWE bits of the layer nearest <paramref name="z"/> (Mobius <c>NodeLoc.set</c>, NodeLoc.java:36-45); All when no geo.</summary>
    internal byte CellNsweAt(int gx, int gy, int z)
    {
        CellAt(gx, gy, z, out _, out byte n);
        return n;
    }
}

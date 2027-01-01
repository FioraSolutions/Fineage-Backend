namespace Fineage.QaBots.Motors;

/// <summary>
/// Indoor exit polylines for starter temples, transcribed from Fineage QA scenarios
/// (smoke-2a-mini.yaml, smoke-2a-starters.yaml, q101-full.yaml walk_hall) and class spawns in data/classes.json.
/// </summary>
public static class StarterTempleExits
{
    public sealed record Waypoint(int X, int Y, int Z);

    /// <summary>Cedric's Training Hall interior spawn (-3104) → gremlin platform (-3148).</summary>
    public static readonly Waypoint[] TalkingIslandHumanTempleExit =
    [
        new(-71384, 258304, -3104),
        new(-71292, 258524, -3148),
    ];

    static readonly Waypoint[] ClassSpawnEnvelope =
    [
        new(-71338, 258271, -3104),
        new(-71417, 258270, -3104),
        new(-71453, 258305, -3104),
        new(-71467, 258378, -3104),
    ];

    /// <summary>Still on the newbie hall floor (class creation z=-3104) before the yard at z=-3148.</summary>
    public static bool IsInsideTalkingIslandHallInterior(int x, int y, int z)
    {
        if (z < -3116 || z > -3090)
            return false;
        const int margin = 96;
        int minX = ClassSpawnEnvelope.Min(w => w.X) - margin;
        int maxX = ClassSpawnEnvelope.Max(w => w.X) + margin;
        int minY = ClassSpawnEnvelope.Min(w => w.Y) - margin;
        int maxY = ClassSpawnEnvelope.Max(w => w.Y) + margin;
        return x >= minX && x <= maxX && y >= minY && y <= maxY;
    }

    public static bool RequiresHallExit(int fromX, int fromY, int fromZ, int destX, int destY, int destZ) =>
        IsInsideTalkingIslandHallInterior(fromX, fromY, fromZ)
        && !IsInsideTalkingIslandHallInterior(destX, destY, destZ);

    /// <summary>Forward waypoints only — skips legs already at or behind the bot along the exit polyline.</summary>
    public static IReadOnlyList<Waypoint> ResolveApproachWaypoints(int fromX, int fromY, int fromZ, int destX, int destY, int destZ)
    {
        if (!RequiresHallExit(fromX, fromY, fromZ, destX, destY, destZ))
            return [];

        int start = 0;
        for (int i = 0; i < TalkingIslandHumanTempleExit.Length; i++)
        {
            var wp = TalkingIslandHumanTempleExit[i];
            if (MotorGeometry.IsArrived(fromX, fromY, fromZ, wp.X, wp.Y, wp.Z))
                start = i + 1;
        }

        if (start >= TalkingIslandHumanTempleExit.Length)
            return [];

        var slice = new Waypoint[TalkingIslandHumanTempleExit.Length - start];
        Array.Copy(TalkingIslandHumanTempleExit, start, slice, 0, slice.Length);
        return slice;
    }

    /// <summary>Next catalog exit waypoint ahead of the bot (for stuck recovery), or null if none.</summary>
    public static Waypoint? NextForwardExitWaypoint(int fromX, int fromY, int fromZ)
    {
        foreach (var wp in ResolveApproachWaypoints(fromX, fromY, fromZ, destX: -71292, destY: 258524, destZ: -3148))
            return wp;
        return null;
    }
}
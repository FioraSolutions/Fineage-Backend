namespace Fineage.QaBots.Motors;

/// <summary>Indoor exit polylines for starter temples (Mobius creation-point halls).</summary>
public static class StarterTempleExits
{
    public sealed record Waypoint(int X, int Y, int Z);

    /// <summary>Sedrick's Training Hall (human TI) — inside hall → door → courtyard toward village.</summary>
    public static readonly Waypoint[] TalkingIslandHumanTemple =
    [
        new(-71420, 258300, -3104),
        new(-71540, 258360, -3112),
        new(-71680, 258420, -3120),
        new(-71880, 258480, -3128),
        new(-72100, 258520, -3136),
    ];

    public static bool IsInsideTalkingIslandStarterTemple(int x, int y, int z)
    {
        if (Math.Abs(z - -3104) > 96 && z > -3140)
            return false;
        return x is >= -71700 and <= -71000 && y is >= 258200 and <= 258450;
    }

    /// <summary>When a move target lies outside the hall but we're still inside walls, walk exit waypoints first.</summary>
    public static IReadOnlyList<Waypoint> ResolveApproachWaypoints(int fromX, int fromY, int fromZ, int destX, int destY, int destZ)
    {
        if (!IsInsideTalkingIslandStarterTemple(fromX, fromY, fromZ))
            return [];
        if (IsInsideTalkingIslandStarterTemple(destX, destY, destZ))
            return [];
        return TalkingIslandHumanTemple;
    }
}
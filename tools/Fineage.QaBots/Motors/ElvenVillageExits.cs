namespace Fineage.QaBots.Motors;

/// <summary>Walk-out polyline from Elven Village peace toward elven_starting forest spawns.</summary>
public static class ElvenVillageExits
{
    /// <summary>elf_town_peace1 southern gate toward elf_start_peace1 (data/peace-zones.json).</summary>
    /// <summary>Verified against 21_19 geodata from village plaza toward elf_start_peace1 / elven_starting spawns.</summary>
    public static readonly StarterTempleExits.Waypoint[] ElvenVillageToForestExit =
    [
        new(45528, 46536, -2984),
        new(45912, 42088, -3464),
        new(45816, 42120, -3464),
        new(45366, 38626, -3450),
        new(44723, 39030, -3450),
    ];

    public static bool IsInsideElvenVillagePeace(int x, int y, int z)
    {
        if (z < -3511 || z > -2011)
            return false;
        return x >= 42343 && x <= 48400 && y >= 46486 && y <= 52947;
    }

    public static bool RequiresVillageExit(int fromX, int fromY, int fromZ, int destX, int destY, int destZ) =>
        IsInsideElvenVillagePeace(fromX, fromY, fromZ)
        && !IsInsideElvenVillagePeace(destX, destY, destZ)
        && MotorGeometry.Distance2d(fromX, fromY, destX, destY) > MotorGeometry.MaxMoveSegment2d;

    public static IReadOnlyList<StarterTempleExits.Waypoint> ResolveApproachWaypoints(
        int fromX,
        int fromY,
        int fromZ,
        int destX,
        int destY,
        int destZ)
    {
        if (!IsInsideElvenVillagePeace(fromX, fromY, fromZ))
            return [];

        var slice = new List<StarterTempleExits.Waypoint>();
        StarterTempleExits.AppendForwardSlice(slice, fromX, fromY, fromZ, ElvenVillageToForestExit);
        if (slice.Count == 0 && RequiresVillageExit(fromX, fromY, fromZ, destX, destY, destZ))
            StarterTempleExits.AppendForwardSliceTowardDestination(slice, fromX, fromY, fromZ, ElvenVillageToForestExit, destX, destY);
        return slice;
    }
}
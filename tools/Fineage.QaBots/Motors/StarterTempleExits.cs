using Fineage.QaBots.Oracle;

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

    /// <summary>
    /// TI mage school (Einhovant) → village gate → outdoor gremlin road (data/peace-zones.json mage_start_peace_2,
    /// data/spawns/ti_village.json npc 30001, data/spawns/ti_village_road.json gremlin 20001).
    /// </summary>
    public static readonly Waypoint[] TalkingIslandMageStarterExit =
    [
        new(-88576, 248162, -3340),
        new(-86706, 252106, -3716),
    ];

    public static readonly Waypoint[] TalkingIslandMageToVillageExit =
    [
        new(-88576, 248162, -3340),
        new(-86385, 243267, -3717),
        new(-82428, 245203, -3712),
        new(-71300, 259500, -3120),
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

    /// <summary>Cedric training hall interior + gremlin yard (class spawn z=-3104 / outdoor platform).</summary>
    public static bool IsInTalkingIslandCedricTrainingArea(int x, int y, int z)
    {
        if (IsInsideTalkingIslandHallInterior(x, y, z))
            return true;
        if (z < -3160 || z > -3070)
            return false;
        return x >= -71_600 && x <= -70_900 && y >= 258_150 && y <= 258_650;
    }

    /// <summary>Exit polyline for Cedric's hall toward outdoor gremlin road (no TI village detour).</summary>
    public static IReadOnlyList<Waypoint> ResolveHumanHallExitForward(
        int fromX,
        int fromY,
        int fromZ,
        int destX,
        int destY,
        int destZ)
    {
        if (!RequiresHallExit(fromX, fromY, fromZ, destX, destY, destZ)
            && !IsInTalkingIslandCedricTrainingArea(fromX, fromY, fromZ))
            return Array.Empty<Waypoint>();

        var slice = new List<Waypoint>();
        AppendForwardSliceTowardDestination(slice, fromX, fromY, fromZ, TalkingIslandHumanTempleExit, destX, destY);
        if (slice.Count == 0)
            AppendForwardSlice(slice, fromX, fromY, fromZ, TalkingIslandHumanTempleExit);
        return slice;
    }

    /// <summary>Forward waypoints only — skips legs already at or behind the bot along the exit polyline.</summary>
    public static bool IsInsideTalkingIslandMageStarter(int x, int y, int z)
    {
        if (z < -4043 || z > -2659)
            return false;
        return x >= -91512 && x <= -88418 && y >= 247096 && y <= 250239;
    }

    static bool RequiresMageStarterExit(int fromX, int fromY, int fromZ, int destX, int destY, int destZ) =>
        IsInsideTalkingIslandMageStarter(fromX, fromY, fromZ)
        && (!IsInsideTalkingIslandMageStarter(destX, destY, destZ)
            || QaTiMageStarterPeace.Contains(fromX, fromY, fromZ) && !QaTiMageStarterPeace.Contains(destX, destY, destZ)
            || MotorGeometry.Distance2d(fromX, fromY, destX, destY) > MotorGeometry.MaxMoveSegment2d);

    const int MageSchoolExitDoorX = -88576;
    const int MageSchoolExitDoorY = 248162;
    public const int NearMageSchoolExitRadius2d = 250;

    public static bool IsNearTalkingIslandMageSchoolExit(int x, int y, int z)
    {
        int exitZ = QaGeoEngine.SnapGroundZ(MageSchoolExitDoorX, MageSchoolExitDoorY, z);
        return MotorGeometry.Distance2d(x, y, MageSchoolExitDoorX, MageSchoolExitDoorY) <= NearMageSchoolExitRadius2d
            || MotorGeometry.IsArrived(x, y, z, MageSchoolExitDoorX, MageSchoolExitDoorY, exitZ);
    }

    /// <summary>Exit polyline for the mage school only (no TI village detour polyline).</summary>
    public static IReadOnlyList<Waypoint> ResolveMageStarterExitForward(int fromX, int fromY, int fromZ, int destX, int destY, int destZ)
    {
        if (!RequiresMageStarterExit(fromX, fromY, fromZ, destX, destY, destZ))
            return Array.Empty<Waypoint>();
        var slice = new List<Waypoint>();
        AppendForwardSliceTowardDestination(slice, fromX, fromY, fromZ, TalkingIslandMageStarterExit, destX, destY);
        return slice;
    }

    public static IReadOnlyList<Waypoint> ResolveApproachWaypoints(int fromX, int fromY, int fromZ, int destX, int destY, int destZ)
    {
        var combined = new List<Waypoint>();
        if (RequiresMageStarterExit(fromX, fromY, fromZ, destX, destY, destZ))
        {
            Waypoint[] polyline = IsLocalMageOutskirtsDestination(fromX, fromY, destX, destY)
                ? TalkingIslandMageStarterExit
                : TalkingIslandMageToVillageExit;
            AppendForwardSlice(combined, fromX, fromY, fromZ, polyline);
        }

        combined.AddRange(ElvenVillageExits.ResolveApproachWaypoints(fromX, fromY, fromZ, destX, destY, destZ));
        if (RequiresHallExit(fromX, fromY, fromZ, destX, destY, destZ))
            AppendForwardSlice(combined, fromX, fromY, fromZ, TalkingIslandHumanTempleExit);
        return combined;
    }

    static bool IsLocalMageOutskirtsDestination(int fromX, int fromY, int destX, int destY) =>
        MotorGeometry.Distance2d(fromX, fromY, destX, destY) <= 8_500;

    internal static void AppendForwardSlice(List<Waypoint> dest, int fromX, int fromY, int fromZ, Waypoint[] polyline)
    {
        int start = 0;
        for (int i = 0; i < polyline.Length; i++)
        {
            var wp = polyline[i];
            if (MotorGeometry.IsArrived(fromX, fromY, fromZ, wp.X, wp.Y, wp.Z))
                start = i + 1;
        }

        for (int i = start; i < polyline.Length; i++)
            dest.Add(polyline[i]);
    }

    internal static void AppendForwardSliceTowardDestination(
        List<Waypoint> dest,
        int fromX,
        int fromY,
        int fromZ,
        Waypoint[] polyline,
        int destX,
        int destY)
    {
        int fromDist = MotorGeometry.Distance2d(fromX, fromY, destX, destY);
        foreach (Waypoint wp in polyline)
        {
            if (MotorGeometry.IsArrived(fromX, fromY, fromZ, wp.X, wp.Y, wp.Z))
                continue;

            int wpDist = MotorGeometry.Distance2d(wp.X, wp.Y, destX, destY);
            if (wpDist + MotorGeometry.GeodataCellUnits >= fromDist)
                continue;

            dest.Add(wp);
        }

        if (dest.Count == 0)
            AppendForwardSlice(dest, fromX, fromY, fromZ, polyline);
    }

    /// <summary>Next catalog exit waypoint ahead of the bot (for stuck recovery), or null if none.</summary>
    public static Waypoint? NextForwardExitWaypoint(int fromX, int fromY, int fromZ, int destX, int destY, int destZ)
    {
        foreach (var wp in ResolveApproachWaypoints(fromX, fromY, fromZ, destX, destY, destZ))
            return wp;
        return null;
    }

    /// <summary>Remaining 2D distance along <see cref="TalkingIslandMageStarterExit"/> from the bot to the outdoor leg.</summary>
    public static int RemainingMageStarterExitDistance2d(int fromX, int fromY, int fromZ)
    {
        Waypoint outdoor = TalkingIslandMageStarterExit[^1];
        IReadOnlyList<Waypoint> legs = ResolveMageStarterExitForward(fromX, fromY, fromZ, outdoor.X, outdoor.Y, outdoor.Z);
        if (legs.Count == 0)
            return MotorGeometry.Distance2d(fromX, fromY, outdoor.X, outdoor.Y);

        int total = MotorGeometry.Distance2d(fromX, fromY, legs[0].X, legs[0].Y);
        for (int i = 0; i < legs.Count - 1; i++)
        {
            total += MotorGeometry.Distance2d(legs[i].X, legs[i].Y, legs[i + 1].X, legs[i + 1].Y);
        }

        Waypoint last = legs[^1];
        total += MotorGeometry.Distance2d(last.X, last.Y, outdoor.X, outdoor.Y);
        return total;
    }
}
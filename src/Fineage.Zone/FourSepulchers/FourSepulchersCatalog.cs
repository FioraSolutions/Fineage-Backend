namespace Fineage.Zone.FourSepulchers;

/// <summary>aCis <c>FourSepulchersManager.initFixedInfo</c> and imperial tomb exit (#1734 PR10).</summary>
public static class FourSepulchersCatalog
{
    public const int EntrancePassItemId = 7075;
    public const int ChapelKeyItemId = 7260;
    public const int GhostOfWigothNpcId = 31452;
    public const int KeyBoxNpcIdMin = 31455;
    public const int KeyBoxNpcIdMax = 31467;

    public static readonly int[] ManagerNpcIds = [31_921, 31_922, 31_923, 31_924];

    /// <summary>Mobius gatekeeper teleport — Four Sepulchers antechamber.</summary>
    public const int ImperialTombExitX = 186_699;
    public const int ImperialTombExitY = -75_915;
    public const int ImperialTombExitZ = -2826;

    static readonly (int X, int Y, int Z)[] HallRoom1Spawns =
    [
        (181_632, -85_587, -7218),
        (179_963, -88_978, -7218),
        (173_217, -86_132, -7218),
        (175_608, -82_296, -7218)
    ];

    /// <summary>Gatekeeper npc id → door id (Mobius <c>data/doors.json</c> royal_rush_door rows).</summary>
    static readonly (int GatekeeperNpcId, int DoorId)[] Gatekeepers =
    [
        (31_925, 25_150_012),
        (31_926, 25_150_013),
        (31_927, 25_150_014),
        (31_928, 25_150_015),
        (31_929, 25_150_016),
        (31_930, 25_150_002),
        (31_931, 25_150_003),
        (31_932, 25_150_004),
        (31_933, 25_150_005),
        (31_934, 25_150_006),
        (31_935, 25_150_032),
        (31_936, 25_150_033),
        (31_937, 25_150_034),
        (31_938, 25_150_035),
        (31_939, 25_150_036),
        (31_940, 25_150_022),
        (31_941, 25_150_023),
        (31_942, 25_150_024),
        (31_943, 25_150_025),
        (31_944, 25_150_026)
    ];

    /// <summary>Per-hall final gatekeepers that spawn Shadow of Halisha when opened.</summary>
    static readonly int[] FinalGatekeeperNpcIds = [31_929, 31_934, 31_939, 31_944];

    /// <summary>layout × hall → Halisha template id (aCis <c>_shadowSpawnLoc</c> column).</summary>
    static readonly int[,] HalishaNpcByLayoutAndHall =
    {
        { 25_339, 25_349, 25_346, 25_342 },
        { 25_342, 25_339, 25_349, 25_346 },
        { 25_346, 25_342, 25_339, 25_349 },
        { 25_349, 25_346, 25_342, 25_339 }
    };

    static readonly (int X, int Y, int Z, int Heading)[,] HalishaSpawns =
    {
        {
            (191_231, -85_574, -7216, 33_380),
            (189_534, -88_969, -7216, 32_768),
            (173_195, -76_560, -7215, 49_277),
            (175_591, -72_744, -7215, 49_317)
        },
        {
            (191_231, -85_574, -7216, 33_380),
            (189_534, -88_969, -7216, 32_768),
            (173_195, -76_560, -7215, 49_277),
            (175_591, -72_744, -7215, 49_317)
        },
        {
            (191_231, -85_574, -7216, 33_380),
            (189_534, -88_969, -7216, 32_768),
            (173_195, -76_560, -7215, 49_277),
            (175_591, -72_744, -7215, 49_317)
        },
        {
            (191_231, -85_574, -7216, 33_380),
            (189_534, -88_969, -7216, 32_768),
            (173_195, -76_560, -7215, 49_277),
            (175_591, -72_744, -7215, 49_317)
        }
    };

    public static int HallIndex(int managerNpcId)
    {
        for (int i = 0; i < ManagerNpcIds.Length; i++)
        {
            if (ManagerNpcIds[i] == managerNpcId)
                return i;
        }

        return -1;
    }

    public static bool IsManagerNpc(int npcId) => HallIndex(npcId) >= 0;

    public static (int X, int Y, int Z) HallRoom1Spawn(int hallIndex)
    {
        var row = HallRoom1Spawns[hallIndex];
        return (row.X, row.Y, row.Z);
    }

    public static bool TryDoorForGatekeeper(int gatekeeperNpcId, out int doorId)
    {
        foreach (var (gk, door) in Gatekeepers)
        {
            if (gk == gatekeeperNpcId)
            {
                doorId = door;
                return true;
            }
        }

        doorId = 0;
        return false;
    }

    public const int GatekeepersPerHall = 5;

    public static int HallIndexForGatekeeper(int gatekeeperNpcId)
    {
        for (int i = 0; i < Gatekeepers.Length; i++)
        {
            if (Gatekeepers[i].GatekeeperNpcId == gatekeeperNpcId)
                return i / GatekeepersPerHall;
        }

        return -1;
    }

    public static int RoomIndexForGatekeeper(int gatekeeperNpcId)
    {
        for (int i = 0; i < Gatekeepers.Length; i++)
        {
            if (Gatekeepers[i].GatekeeperNpcId == gatekeeperNpcId)
                return i % GatekeepersPerHall;
        }

        return -1;
    }

    public static bool IsFinalGatekeeper(int gatekeeperNpcId) =>
        Array.IndexOf(FinalGatekeeperNpcIds, gatekeeperNpcId) >= 0;

    public static bool IsKeyBoxNpc(int npcId) => npcId is >= KeyBoxNpcIdMin and <= KeyBoxNpcIdMax;

    public static int HalishaNpcId(int layoutIndex, int hallIndex) =>
        HalishaNpcByLayoutAndHall[layoutIndex % 4, hallIndex];

    public static (int X, int Y, int Z, int Heading) HalishaSpawn(int layoutIndex, int hallIndex) =>
        HalishaSpawns[layoutIndex % 4, hallIndex];

    public static IReadOnlyList<int> AllHallDoorIds()
    {
        var list = new List<int>(Gatekeepers.Length);
        foreach (var (_, door) in Gatekeepers)
            list.Add(door);
        return list;
    }
}
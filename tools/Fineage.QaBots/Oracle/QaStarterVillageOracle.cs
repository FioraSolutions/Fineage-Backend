namespace Fineage.QaBots.Oracle;

/// <summary>Maps world coordinates to <see cref="HuntingGroundCatalog"/> <c>StarterVillage</c> so hunters never cross continents.</summary>
public static class QaStarterVillageOracle
{
    public const int LevelBandTolerance = 4;
    public const int LevelBandLowTolerance = 4;

    public static string? ResolveStarterVillage(int x, int y, int z)
    {
        if (QaElvenVillagePeace.Contains(x, y, z)
            || QaPeaceZoneIndex.IsInsideZoneNamePrefix(x, y, z, "elf_"))
            return "Elven Village";

        if (QaPeaceZoneIndex.IsInsideZoneNamePrefix(x, y, z, "darkelf_"))
            return "Dark Elven Village";

        if (QaPeaceZoneIndex.IsInsideZoneNamePrefix(x, y, z, "dwarf_")
            || QaPeaceZoneIndex.IsInsideZoneNamePrefix(x, y, z, "dwarven_"))
            return "Dwarven Village";

        if (QaPeaceZoneIndex.IsInsideZoneNamePrefix(x, y, z, "orc_"))
            return "Orc Village";

        if (QaTiMageStarterPeace.Contains(x, y, z)
            || IsInsideTalkingIslandHallInterior(x, y, z)
            || QaPeaceZoneIndex.IsInsideZoneNamePrefix(x, y, z, "talking_island_"))
            return "Talking Island";

        if (IsTalkingIslandOutdoorEnvelope(x, y, z))
            return "Talking Island";

        return null;
    }

    public static bool IsInsideTalkingIslandHallInterior(int x, int y, int z) =>
        z is >= -3116 and <= -3090
        && x is >= -71450 and <= -71300
        && y is >= 258220 and <= 258400;

    /// <summary>Cedric training hall interior plus gremlin yard (spawn-table scope only; navigation uses geo paths).</summary>
    public static bool IsInTalkingIslandCedricTrainingArea(int x, int y, int z)
    {
        if (IsInsideTalkingIslandHallInterior(x, y, z))
            return true;
        if (z < -3160 || z > -3070)
            return false;
        return x >= -71_600 && x <= -70_900 && y >= 258_150 && y <= 258_650;
    }

    static bool IsTalkingIslandOutdoorEnvelope(int x, int y, int z)
    {
        if (z < -4200 || z > -2500)
            return false;
        return x is >= -97_000 and <= -64_000 && y is >= 236_000 and <= 263_000;
    }

    public static bool LevelMatchesBand(HuntingGround ground, int playerLevel, int extraHighLevels = 0) =>
        playerLevel >= ground.MinPlayerLevel - LevelBandLowTolerance
        && playerLevel <= ground.MaxPlayerLevel + extraHighLevels;

    public static IEnumerable<HuntingGround> GroundsInRegion(string starterVillage, int playerLevel, int extraHighLevels = 0) =>
        HuntingGroundCatalog.All.Where(g =>
            string.Equals(g.StarterVillage, starterVillage, StringComparison.OrdinalIgnoreCase)
            && LevelMatchesBand(g, playerLevel, extraHighLevels));
}
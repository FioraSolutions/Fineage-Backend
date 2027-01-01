using Fineage.QaBots.Motors;

namespace Fineage.QaBots.Oracle;

/// <summary>Maps world coordinates to <see cref="HuntingGroundCatalog"/> <c>StarterVillage</c> so hunters never cross continents.</summary>
public static class QaStarterVillageOracle
{
    public const int LevelBandTolerance = 4;
    public const int LevelBandLowTolerance = 4;

    public static string? ResolveStarterVillage(int x, int y, int z)
    {
        if (ElvenVillageExits.IsInsideElvenVillagePeace(x, y, z)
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
            || StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z)
            || StarterTempleExits.IsInsideTalkingIslandHallInterior(x, y, z)
            || QaPeaceZoneIndex.IsInsideZoneNamePrefix(x, y, z, "talking_island_"))
            return "Talking Island";

        if (IsTalkingIslandOutdoorEnvelope(x, y, z))
            return "Talking Island";

        return null;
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
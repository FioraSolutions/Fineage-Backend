namespace Fineage.QaBots.Navigation;

/// <summary>
/// Non-open-world / instance map regions in <c>map-regions.json</c> with no walkable overworld geodata.
/// Every other town respawn and every character-creation spawn stays in the path suite.
/// </summary>
public static class QaSpawnPathExclusions
{
    public static bool IsExcluded(string caseLabel) =>
        ExcludedTownLabels.Contains(caseLabel);

    static readonly HashSet<string> ExcludedTownLabels = new(StringComparer.Ordinal)
    {
        "town_border_of_nightmare",
        "town_coliseum",
        "town_monster_race",
        "town_hellbound",
        "town_secret_area",
        "town_underground_coliseum",
        "town_krateis_cube",
        "town_olympiad_stadium",
    };
}
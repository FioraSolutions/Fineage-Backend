using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Fineage#3185 Step 0 / PR A: real <c>21_19.l2j</c> pathfinding around Sentinel Kendell (Elven Village stairs).
/// </summary>
public sealed class GeoElvenVillageKendellPathTests
{
    const int KendellX = 47_595;
    const int KendellY = 51_569;
    const int KendellZ = -2_992;

    readonly GeoEngine _geo;

    public GeoElvenVillageKendellPathTests()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        Assert.False(string.IsNullOrEmpty(dir), "data/geodata directory is required (run scripts/fetch-geodata.sh)");
        string file = Path.Combine(dir!, "21_19.l2j");
        Assert.True(File.Exists(file), $"missing required geodata region file {file}");
        _geo = GeoEngine.LoadDirectory(dir!);
        Assert.True(_geo.HasGeo(KendellX, KendellY));
    }

    static GeoPathSearch.Status RunSearch(GeoEngine geo, int ox, int oy, int oz, int tx, int ty, int tz, out int expansions)
    {
        var search = geo.BeginPath(ox, oy, oz, tx, ty, tz);
        while (search.Step(10_000) == GeoPathSearch.Status.Running)
        {
        }

        expansions = search.Expansions;
        return search.Current;
    }

    [Theory]
    [InlineData(47_200, 51_800, -2_992, "NW_stairs")]
    [InlineData(47_450, 51_750, -2_992, "pillar_guess")]
    public void Kendell_playtest_probes_find_path_from_off_post_to_home(int x, int y, int z, string _)
    {
        var status = RunSearch(_geo, x, y, z, KendellX, KendellY, KendellZ, out int expansions);
        Assert.Equal(GeoPathSearch.Status.Found, status);
        Assert.InRange(expansions, 1, GeoEngine.PathMaxNodes);
        var path = _geo.FindPath(x, y, z, KendellX, KendellY, KendellZ);
        Assert.NotNull(path);
        Assert.NotEmpty(path!);
    }

    [Fact]
    public void Kendell_round_trip_NW_stairs_matches_Step0_node_budget()
    {
        int expansionsToHome = 0;
        Assert.Equal(GeoPathSearch.Status.Found,
            RunSearch(_geo, 47_200, 51_800, KendellZ, KendellX, KendellY, KendellZ, out expansionsToHome));
        Assert.InRange(expansionsToHome, 20, 40);

        int expansionsFromHome = 0;
        Assert.Equal(GeoPathSearch.Status.Found,
            RunSearch(_geo, KendellX, KendellY, KendellZ, 47_200, 51_800, KendellZ, out expansionsFromHome));
        Assert.InRange(expansionsFromHome, 20, 45);
    }
}
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class MapRegionCatalogTests
{
    const int ElfX = 46045, ElfY = 41251;

    [Fact]
    public void ResolveTownRespawn_picks_chaotic_ring_when_karma_positive()
    {
        var catalog = MapRegionCatalog.LoadDefault();
        var region = catalog.At(ElfX, ElfY)!;
        var rng = new Random(2);
        var point = catalog.ResolveTownRespawn(ElfX, ElfY, karma: 240, rng);
        Assert.True(point.IsChaotic);
        Assert.Contains(region.RespawnPoints, pt => pt.IsChaotic && pt.X == point.X && pt.Y == point.Y && pt.Z == point.Z);
    }

    [Fact]
    public void ResolveTownRespawn_uses_normal_square_when_karma_is_zero()
    {
        var catalog = MapRegionCatalog.LoadDefault();
        var region = catalog.At(ElfX, ElfY)!;
        var rng = new Random(2);
        var point = catalog.ResolveTownRespawn(ElfX, ElfY, karma: 0, rng);
        Assert.False(point.IsChaotic);
        Assert.Equal("normal", point.Kind, ignoreCase: true);
        Assert.Contains(region.RespawnPoints,
            pt => !pt.IsChaotic && pt.Kind == "normal" && pt.X == point.X && pt.Y == point.Y && pt.Z == point.Z);
    }

    [Fact]
    public void ResolveTownRespawn_falls_back_to_normal_when_no_chaotic_points_exist()
    {
        const string json = """
            {
              "defaultRegion": "tiny_town",
              "regions": [{
                "name": "tiny_town",
                "town": "Tiny",
                "castle": 0,
                "locId": 1,
                "maps": [[21, 19]],
                "respawnPoints": [
                  { "x": 100, "y": 200, "z": -3000, "kind": "normal" }
                ]
              }]
            }
            """;
        var catalog = MapRegionCatalog.Parse(json, "test-no-chaotic");
        var point = catalog.ResolveTownRespawn(35_000, 35_000, karma: 999, new Random(0));
        Assert.Equal((100, 200, -3000), (point.X, point.Y, point.Z));
    }
}
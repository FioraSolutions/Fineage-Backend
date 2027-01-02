using Fineage.QaBots.Navigation;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class L2MapTileTests
{
    [Fact]
    public void FormatLabel_matches_geodata_tile_naming()
    {
        (int rx, int ry) = L2MapTile.MapRegionOf(83400, 147900);
        string label = L2MapTile.FormatLabel(83400, 147900);
        Assert.Equal($"{rx}_{ry}", label);
        Assert.Contains('_', label);
    }

    [Fact]
    public void SpatialBucket_uses_floor_div_for_negative_coords()
    {
        (int bx, int by) = L2MapTile.SpatialBucket(-100, -50, 256);
        Assert.Equal(-1, bx);
        Assert.Equal(-1, by);
    }
}
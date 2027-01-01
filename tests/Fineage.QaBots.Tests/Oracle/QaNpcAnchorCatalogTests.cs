using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests.Oracle;

public sealed class QaNpcAnchorCatalogTests
{
    [Fact]
    public void Talking_island_soulshot_merchant_anchor_matches_ti_village_spawn()
    {
        Assert.True(QaNpcAnchorCatalog.TryGet(30004, out int x, out int y, out int z));
        Assert.InRange(x, -85000, -83000);
        Assert.InRange(y, 239000, 241000);
        Assert.Equal(-3720, z);
    }

    [Fact]
    public void Newbie_gremlin_anchor_exists_for_out_of_aoi_travel()
    {
        Assert.True(QaNpcAnchorCatalog.TryGet(18342, out int x, out int y, out int z));
        Assert.InRange(x, -72000, -70000);
        Assert.InRange(y, 258000, 259000);
        Assert.NotEqual(0, z);
    }
}
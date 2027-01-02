using Fineage.Game.Services;
using Fineage.LoadTest.Travel;
using Fineage.QaBots.Navigation;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class GatekeeperEdgeWeightingTests
{
    [Fact]
    public void TeleportRules_free_NORMAL_below_level_40()
    {
        int fee = TeleportRules.Quote(TeleportRules.Normal, level: 10, feeCount: 36_000, DateTimeOffset.UtcNow);
        Assert.Equal(0, fee);
    }

    [Fact]
    public void TeleportRules_charges_adena_above_free_level()
    {
        int fee = TeleportRules.Quote(TeleportRules.Normal, level: 41, feeCount: 36_000, DateTimeOffset.UtcNow);
        Assert.Equal(36_000, fee);
    }

    [Fact]
    public void Macro_gatekeeper_edge_index_uses_datapack_rows_not_hardcoded_coords()
    {
        string dataDir = GatekeeperDirectory.ResolveDataDir(null);
        var catalog = TeleportCatalog.Load(dataDir);
        var directory = GatekeeperDirectory.Load(dataDir);
        var edges = MacroGatekeeperEdgeIndex.Build(catalog, directory, DateTimeOffset.UtcNow, playerLevel: 41);
        Assert.NotEmpty(edges);
        Assert.All(edges, e =>
        {
            Assert.NotEqual(0, e.GatekeeperNpcId);
            Assert.True(directory.NpcIds.Contains(e.GatekeeperNpcId));
            Assert.Equal(TeleportCatalog.AdenaItemId, catalog.Find(e.GatekeeperNpcId, e.TeleportList)!.Find(e.DestinationId)!.FeeItemId);
        });
    }
}
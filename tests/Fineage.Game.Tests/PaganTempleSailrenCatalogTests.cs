using Fineage.Zone.PaganTemple;
using Fineage.Zone.PrimevalIsle;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>aCis Interlude C6 Pagan Temple + Sailren shared constants (#1734 PR8).</summary>
public sealed class PaganTempleSailrenCatalogTests
{
    [Fact]
    public void Pagan_temple_catalog_matches_chapel_gate_datapack_ids()
    {
        Assert.Equal(19_160_001, PaganTempleMechanicsCatalog.RoseGateDoorId);
        Assert.Equal(19_160_010, PaganTempleMechanicsCatalog.InnerGateDoorId1);
        Assert.Equal(19_160_011, PaganTempleMechanicsCatalog.InnerGateDoorId2);
        Assert.Equal(8064, PaganTempleMechanicsCatalog.VisitorsMarkItemId);
        Assert.Equal(8065, PaganTempleMechanicsCatalog.FadedVisitorsMarkItemId);
        Assert.Equal(8067, PaganTempleMechanicsCatalog.PagansMarkItemId);
    }

    [Fact]
    public void Sailren_catalog_lists_wave_npcs_in_order()
    {
        Assert.Equal(32_109, SailrenMechanicsCatalog.StatueNpcId);
        Assert.Equal(8784, SailrenMechanicsCatalog.GazkhItemId);
        Assert.Equal(110_011, SailrenMechanicsCatalog.BossZoneId);
        Assert.True(SailrenMechanicsCatalog.IsEncounterWaveNpc(SailrenMechanicsCatalog.VelociraptorNpcId));
        Assert.True(SailrenMechanicsCatalog.IsEncounterWaveNpc(SailrenMechanicsCatalog.PterosaurNpcId));
        Assert.True(SailrenMechanicsCatalog.IsEncounterWaveNpc(SailrenMechanicsCatalog.TyrannosaurusNpcId));
        Assert.True(SailrenMechanicsCatalog.IsEncounterWaveNpc(SailrenMechanicsCatalog.BossNpcId));
        Assert.False(SailrenMechanicsCatalog.IsEncounterWaveNpc(Gremlin));
    }

    const int Gremlin = 20_001;
}
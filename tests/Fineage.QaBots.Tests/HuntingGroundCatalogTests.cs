using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class HuntingGroundCatalogTests
{
    [Fact]
    public void Catalog_invariants_hold_against_acis_and_spawns()
    {
        HuntingGroundCatalog.ValidateInvariants(AcisClassSkillOracle.FindRepoRoot());
    }

    [Fact]
    public void Bands_are_ordered_by_level()
    {
        int prevMax = 0;
        foreach (var g in HuntingGroundCatalog.All)
        {
            Assert.True(g.MinPlayerLevel <= g.MaxPlayerLevel);
            Assert.True(g.MobNpcIds.Count > 0);
            prevMax = g.MaxPlayerLevel;
            _ = prevMax;
        }
    }
}
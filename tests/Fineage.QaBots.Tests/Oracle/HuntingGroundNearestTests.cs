using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests.Oracle;

public sealed class HuntingGroundNearestTests
{
    [Fact]
    public void Ti_mage_starter_still_targets_nearest_ti_gremlins_not_orc_barracks()
    {
        var ground = HuntingGroundSelector.SelectNearestForPosition(
            -88936,
            249160,
            -3340,
            playerLevel: 1);

        Assert.Equal("ti_gremlins", ground.Id);
    }

    [Fact]
    public void Elven_village_position_prefers_elven_starting_over_ti_gremlins()
    {
        var ground = HuntingGroundSelector.SelectNearestForPosition(
            46228,
            41667,
            -3450,
            playerLevel: 6,
            preferredGroundId: "ti_gremlins");

        Assert.Equal("elven_starting", ground.Id);
    }
}
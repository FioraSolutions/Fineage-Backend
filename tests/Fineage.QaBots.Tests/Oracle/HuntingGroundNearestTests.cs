using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests.Oracle;

public sealed class HuntingGroundNearestTests
{
    [Fact]
    public void Ti_mage_starter_targets_einhovant_outskirts_not_village_gremlins()
    {
        var ground = HuntingGroundSelector.SelectNearestForPosition(
            -89005,
            249980,
            -3340,
            playerLevel: 1,
            preferredGroundId: "ti_gremlins");

        Assert.Equal("ti_einhovant_outskirts", ground.Id);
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
using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class HuntingGroundSelectorTests
{
    [Fact]
    public void Level_3_selects_ti_gremlins()
    {
        var ground = HuntingGroundSelector.SelectForLevel(3);
        Assert.Equal("ti_gremlins", ground.Id);
    }

    [Fact]
    public void Explicit_id_round_trips()
    {
        var ground = HuntingGroundSelector.SelectForLevel(99, "cruma_marshlands");
        Assert.Equal("cruma_marshlands", ground.Id);
        Assert.Equal(20157, HuntingGroundSelector.PrimaryMobId(ground));
    }

    [Fact]
    public void Unknown_id_throws()
    {
        Assert.Throws<InvalidOperationException>(() => HuntingGroundSelector.Require("no_such_band"));
    }
}
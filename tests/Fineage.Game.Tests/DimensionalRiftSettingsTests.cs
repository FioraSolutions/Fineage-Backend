using Fineage.Zone.DimensionalRift;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class DimensionalRiftSettingsTests
{
    [Theory]
    [InlineData(1, 18)]
    [InlineData(2, 21)]
    [InlineData(3, 24)]
    [InlineData(4, 27)]
    [InlineData(5, 33)]
    [InlineData(6, 36)]
    public void Entry_cost_matches_acis_c6_tiers(int type, int expected)
    {
        Assert.Equal(expected, DimensionalRiftSettings.Default.EntryCost(type));
    }

    [Fact]
    public void Min_party_size_is_two()
    {
        Assert.Equal(2, DimensionalRiftSettings.Default.MinPartySize);
    }

    [Fact]
    public void Fragment_item_is_dimensional_fragment()
    {
        Assert.Equal(7079, DimensionalRiftSettings.FragmentItemId);
    }
}
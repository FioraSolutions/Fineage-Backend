using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class AcisShopPriceOracleTests
{
    [Theory]
    [MemberData(nameof(ShotRows))]
    public void Qa_shot_and_supply_prices_match_buyLists_xml(int listId, int itemId, int expectedPrice)
    {
        var oracle = new AcisShopPriceOracle(AcisClassSkillOracle.FindRepoRoot());
        Assert.Equal(expectedPrice, oracle.RequirePrice(listId, itemId));
    }

    public static IEnumerable<object[]> ShotRows() =>
        AcisShopPriceOracle.QaShotAndSupplyProducts.Select(p => new object[] { p.ListId, p.ItemId, p.ExpectedPrice });

    [Fact]
    public void Missing_product_throws()
    {
        var oracle = new AcisShopPriceOracle(AcisClassSkillOracle.FindRepoRoot());
        Assert.Throws<InvalidOperationException>(() => oracle.RequirePrice(14, 999_999));
    }
}
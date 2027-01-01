using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests.Oracle;

public sealed class QaSoulshotMerchantResolverTests
{
    [Fact]
    public void Elven_village_uses_nearest_elven_grocer_not_talking_island_trader()
    {
        Assert.True(QaSoulshotMerchantResolver.TryResolveNearest(
            46228,
            41667,
            shotItemId: 1835,
            QaSoulshotMerchantResolver.MaxReach2d,
            out QaSoulshotMerchantOffer offer));

        Assert.Equal(30150, offer.NpcTemplateId);
        Assert.True(offer.Distance2d < QaSoulshotMerchantResolver.MaxReach2d);
        Assert.NotEqual(30004, offer.NpcTemplateId);
    }

    [Fact]
    public void Talking_island_village_still_reaches_trader_30004()
    {
        Assert.True(QaSoulshotMerchantResolver.TryResolveNearest(
            -84200,
            240400,
            shotItemId: 1835,
            QaSoulshotMerchantResolver.MaxReach2d,
            out QaSoulshotMerchantOffer offer));

        Assert.Equal(30004, offer.NpcTemplateId);
    }
}
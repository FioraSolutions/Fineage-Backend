using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaShopBuyOutcomeTests
{
    [Theory]
    [InlineData(ShopProtocol.NotEnoughAdena, "shop_not_enough_adena")]
    [InlineData(ShopProtocol.WeightLimit, "shop_weight_limit")]
    public void Maps_shop_deny_system_messages(int id, string code)
    {
        Assert.True(QaShopBuyOutcome.TryMapShopDeny(id, out string mapped));
        Assert.Equal(code, mapped);
    }

    [Fact]
    public void Detects_denied_buy_after_request_frame()
    {
        var log = new Fineage.LoadTest.Bot.BotObservationLog(botId: 0);
        log.Record(NetOpcode.SystemMessage,
            NetCodec.EncodeSystemMessage(new SystemMessageNetMsg
            {
                Id = ShopProtocol.NotEnoughAdena,
                Text = ShopProtocol.NotEnoughAdenaText,
                Params = []
            }),
            DateTimeOffset.UtcNow);
        var result = QaShopBuyOutcome.TryAfterFrame(log, afterFrame: 0);
        Assert.IsType<QaActionResult.Refused>(result);
        var refused = (QaActionResult.Refused)result!;
        Assert.Equal("shop_not_enough_adena", refused.Code);
    }
}
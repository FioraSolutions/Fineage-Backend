using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>Buy from a merchant and verify adena matches aCis <c>buyLists.xml</c> pricing.</summary>
public sealed class BuyMerchantSupplyBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "buy_merchant_supply";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var step = ctx.CurrentStep ?? throw new InvalidOperationException("buy_merchant_supply requires step fields");
        int merchantId = step.MerchantNpcTemplateId
            ?? throw new InvalidOperationException("buy_merchant_supply requires merchantNpcTemplateId");
        int listId = step.BuyListId ?? throw new InvalidOperationException("buy_merchant_supply requires buyListId");
        int itemId = step.BuyItemId ?? throw new InvalidOperationException("buy_merchant_supply requires buyItemId");
        int count = step.BuyCount ?? throw new InvalidOperationException("buy_merchant_supply requires buyCount");

        var oracle = new AcisShopPriceOracle(AcisClassSkillOracle.FindRepoRoot());
        int unitPrice = oracle.RequirePrice(listId, itemId);
        long expectedSpend = (long)unitPrice * count;

        long adenaBefore = ctx.Bot.Bag.Adena;
        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException("buy_merchant_supply requires QaActionChannel");

        var buy = await channel.BuyFromMerchantAsync(
            merchantId,
            listId,
            itemId,
            count,
            ctx.Ledger,
            ctx.EffectiveCommandBudget,
            ct);
        if (buy is not QaActionResult.Ok)
            return buy;

        long adenaAfter = ctx.Bot.Bag.Adena;
        long spent = adenaBefore - adenaAfter;
        if (spent != expectedSpend)
        {
            return new QaActionResult.Refused(
                "acis_shop_price_mismatch",
                $"expected spend {expectedSpend} adena ({count}x{itemId} @ {unitPrice}), observed {spent}");
        }

        ctx.ProgressCounter++;
        return new QaActionResult.Ok($"bought {count}x{itemId} for {spent} adena (aCis list {listId})");
    }
}
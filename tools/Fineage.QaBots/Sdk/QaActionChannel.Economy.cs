using Fineage.Net.Contract;
using Fineage.QaBots.Behaviors;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    const int MerchantTalkRange = 250;

    public async Task<QaActionResult> BuyFromMerchantAsync(
        int merchantNpcTemplateId,
        int buyListId,
        int itemId,
        int count,
        QaInventoryLedger ledger,
        TimeSpan budget,
        CancellationToken ct)
    {
        if (count <= 0)
            return new QaActionResult.Refused("bad_request", "buy count must be positive");

        long adenaBefore = _bot.Bag.Adena;
        int bagCountBefore = BagCount(itemId);
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        int merchantObjectId = 0;

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.Stats.Disconnected)
                return new QaActionResult.Refused("disconnect", "zone session closed");

            if (TryResolveNpc(merchantNpcTemplateId, MerchantTalkRange, out int npcObjectId, out int dist))
            {
                if (dist <= MerchantTalkRange - 20)
                {
                    merchantObjectId = npcObjectId;
                    break;
                }

                if (_bot.ObservationLog.TryGetEntityPosition(npcObjectId, out int nx, out int ny, out int nz))
                {
                    var move = await MoveToAsync(
                        nx,
                        ny,
                        nz,
                        TimeSpan.FromSeconds(Math.Min(12, (deadline - DateTimeOffset.UtcNow).TotalSeconds)),
                        ct);
                    if (move is QaActionResult.Refused)
                        return move;
                }

                await Task.Delay(100, ct);
                continue;
            }

            await Task.Delay(200, ct);
        }

        if (merchantObjectId == 0)
            return new QaActionResult.Timeout($"merchant template {merchantNpcTemplateId} not in range");

        int mark = _bot.ObservationLog.FrameCount;
        TrackPending("buy", budget, $"list={buyListId} item={itemId} count={count}");
        await _bot.BypassAsync(merchantObjectId, $"Buy {buyListId}", ct);
        await _bot.BuyItemAsync(merchantObjectId, buyListId, itemId, count, ct);

        var result = await WaitUntilAsync(
            deadline - DateTimeOffset.UtcNow,
            ct,
            () =>
            {
                if (_bot.ObservationLog.ContainsRejectAfter(mark, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "buy rejected");
                int bagNow = BagCount(itemId);
                long adenaNow = _bot.Bag.Adena;
                if (bagNow >= bagCountBefore + count && adenaNow < adenaBefore)
                {
                    ledger.Note(QaInventoryChangeCause.Shop,
                        $"buy list={buyListId} item={itemId} count={count} adena {adenaBefore}->{adenaNow}");
                    return new QaActionResult.Ok(
                        $"bought {count}x{itemId}; adena {adenaBefore}->{adenaNow} (delta {adenaNow - adenaBefore})");
                }

                return null;
            },
            "inventory/adena unchanged after buy");

        return result;
    }

    int BagCount(int itemId)
    {
        var snap = QaWorldProjector.Project(_bot);
        return snap.Inventory.Bag.Where(e => e.ItemId == itemId).Sum(e => e.Count) +
               snap.Inventory.Equipped.Where(e => e.ItemId == itemId).Sum(e => e.Count);
    }
}
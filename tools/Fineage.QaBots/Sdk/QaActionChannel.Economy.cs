using Fineage.Net.Contract;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;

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

            var self = QaWorldProjector.Project(_bot);
            if (QaNpcAnchorCatalog.TryGetNearest(merchantNpcTemplateId, self.X, self.Y, out int ax, out int ay, out int az))
            {
                MoveResult move = await Motors.MoveToAsync(ax, ay, az, ct).ConfigureAwait(false);
                if (move.Kind is MoveResultKind.Refused)
                    return new QaActionResult.Refused("move_refused", "could not walk to merchant anchor");
            }
            else
            {
                await Task.Delay(200, ct).ConfigureAwait(false);
            }
        }

        if (merchantObjectId == 0)
            return new QaActionResult.Timeout($"merchant template {merchantNpcTemplateId} not in range");

        int talkFrame = _bot.ObservationLog.FrameCount;
        int htmlBeforeTalk = _bot.ObservationLog.NpcHtmlRevision(merchantObjectId);
        TrackPending("merchant_talk", budget, $"npc={merchantNpcTemplateId} object={merchantObjectId}");
        Trace.Record("out", nameof(NetOpcode.NpcTalk), $"npc={merchantObjectId}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.NpcTalk,
            NetCodec.EncodeNpcTalk(new NpcTalkNetMsg { NpcObjectId = merchantObjectId }),
            ct);

        var opened = await WaitForNpcPageAsync(
            merchantObjectId,
            talkFrame,
            htmlBeforeTalk,
            questId: 0,
            expectCond: null,
            expectItemId: null,
            TimeSpan.FromSeconds(Math.Min(12, (deadline - DateTimeOffset.UtcNow).TotalSeconds)),
            ct);
        if (opened is not QaActionResult.Ok)
            return opened;

        if (!_bot.ObservationLog.TryGetNpcHtml(merchantObjectId, out string? html))
            return new QaActionResult.Timeout("merchant talk produced no NpcHtml");

        var links = QaNpcHtml.Links(html);
        if (!QaMerchantDialog.TryPickBuyLink(links, buyListId, out var buyLink, out int wireListId))
        {
            return new QaActionResult.Refused(
                "no_merchant_buy_link",
                $"merchant {merchantNpcTemplateId} html has no Buy bypass (preferred list {buyListId}, links={links.Count})");
        }

        int bypassFrame = _bot.ObservationLog.FrameCount;
        TrackPending("merchant_open_buy", budget, buyLink.BypassCommand);
        Trace.Record("out", nameof(NetOpcode.BypassRequest), buyLink.BypassCommand, DateTimeOffset.UtcNow);
        await _bot.BypassAsync(merchantObjectId, buyLink.BypassCommand, ct);

        var shopReady = await WaitUntilAsync(
            TimeSpan.FromSeconds(Math.Min(12, (deadline - DateTimeOffset.UtcNow).TotalSeconds)),
            ct,
            () =>
            {
                if (_bot.ObservationLog.ContainsRejectAfter(bypassFrame, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "merchant Buy bypass rejected");
                if (_bot.ObservationLog.ContainsOpcodeAfter(bypassFrame, NetOpcode.BuyList))
                    return new QaActionResult.Ok("BuyList observed");
                return null;
            },
            "no BuyList after merchant Buy bypass");

        if (shopReady is not QaActionResult.Ok)
            return shopReady;

        int mark = _bot.ObservationLog.FrameCount;
        TrackPending("buy", budget, $"list={wireListId} item={itemId} count={count}");
        await _bot.SendZoneAsync(
            NetOpcode.RequestBuyItem,
            NetCodec.EncodeRequestBuyItem(new RequestBuyItemNetMsg
            {
                NpcObjectId = merchantObjectId,
                ListId = wireListId,
                Items = [new ShopCountNet { ItemId = itemId, Count = count }]
            }),
            ct);

        DateTimeOffset? transactionCompleteAt = null;
        var result = await WaitUntilAsync(
            deadline - DateTimeOffset.UtcNow,
            ct,
            () =>
            {
                var outcome = QaShopBuyOutcome.TryAfterFrame(_bot.ObservationLog, mark);
                if (outcome is QaActionResult.Refused denied)
                    return denied;
                if (outcome is QaActionResult.Ok && transactionCompleteAt is null)
                    transactionCompleteAt = DateTimeOffset.UtcNow;

                int bagNow = BagCount(itemId);
                long adenaNow = _bot.Bag.Adena;
                bool bagOk = bagNow >= bagCountBefore + count;
                bool adenaOk = adenaNow < adenaBefore;
                if (bagOk && (adenaOk || outcome is QaActionResult.Ok))
                {
                    ledger.Note(QaInventoryChangeCause.Shop,
                        $"buy list={wireListId} item={itemId} count={count} adena {adenaBefore}->{adenaNow}");
                    return new QaActionResult.Ok(
                        $"bought {count}x{itemId}; adena {adenaBefore}->{adenaNow}");
                }

                if (transactionCompleteAt is not null
                    && DateTimeOffset.UtcNow - transactionCompleteAt.Value > TimeSpan.FromSeconds(25))
                {
                    return new QaActionResult.Refused(
                        "shop_inventory_not_applied",
                        $"transaction complete but bag missing +{count}x{itemId} (have {bagNow - bagCountBefore})");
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
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.Trade;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Mobius sysstring 119: "$c1 has denied your request to trade."</summary>
    public const int SysMsgTradeRequestExpired = 119;

    static bool ValidateOffers(PlayerInventory inventory, List<TradeOfferRow> offers)
    {
        foreach (var row in offers)
        {
            var item = inventory.Find(row.InventoryObjectId);
            if (!TradeRules.OfferStillValid(
                    found: item != null,
                    equipped: item?.IsEquipped == true,
                    stackable: item?.Template.Stackable == true,
                    offeredCount: row.Count,
                    availableCount: item?.Count ?? 0))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Mobius <c>TradeList.doExchange</c>: <c>validateWeight(partnerList.calcItemsWeight())</c> then
    /// <c>validateCapacity(partnerList.countItemsSlots(owner))</c> against the receiving side.
    /// </summary>
    TradeRules.IncomingDeny IncomingDenyOf(ZoneEntity receiver, List<TradeOfferRow> offers)
    {
        if (receiver.Inventory == null || offers.Count == 0)
            return TradeRules.IncomingDeny.None;

        long incoming = 0;
        int slots = 0;
        foreach (var row in offers)
        {
            incoming = checked(incoming + (long)_weights.Of(row.ItemId) * row.Count);
            bool alreadyCarried = receiver.Inventory.FindByItemId(row.ItemId) != null;
            bool stackable = _game.Items.Require(row.ItemId).Stackable;
            slots += WarehouseRules.SlotsFor(stackable, alreadyCarried, (int)Math.Min(int.MaxValue, row.Count));
        }

        return TradeRules.IncomingDenyOf(
            receiver.Inventory.TotalWeight,
            incoming,
            MaxLoadOf(receiver),
            receiver.Inventory.Items.Count,
            slots,
            WarehouseRules.InventorySlots(receiver.Race));
    }

    /// <summary>Mobius sends the same reply to both trade partners, whichever side actually overflowed.</summary>
    void DenyIncomingTrade(ZoneEntity requestor, ZoneEntity partner, TradeRules.IncomingDeny reason)
    {
        int id = reason == TradeRules.IncomingDeny.Slots ? SysMsgInventoryFull : SysMsgWeightLimit;
        string text = reason == TradeRules.IncomingDeny.Slots ? "Your inventory is full." : "You have exceeded the weight limit.";
        NotifyLine(requestor.ObjectId, id, text);
        NotifyLine(partner.ObjectId, id, text);
    }

    /// <summary>One offer row on the trade's settlement: the giver's pieces move to the receiver by instance id.</summary>
    void PostTradeRow(LedgerMove move, ZoneEntity giver, ZoneEntity receiver, TradeOfferRow row)
    {
        var item = giver.Inventory!.Find(row.InventoryObjectId)!;
        IReadOnlyList<int> pieces = item.Template.Stackable ? [] : [item.ObjectId];
        move.Post(LedgerAccount.Inventory(giver.ObjectId), item.ItemId, -row.Count, pieces);
        move.Post(LedgerAccount.Inventory(receiver.ObjectId), item.ItemId, row.Count, pieces);
    }

    static void TransferOfferRow(
        PlayerInventory from,
        PlayerInventory to,
        TradeOfferRow row,
        List<InventoryUpdateEntryMsg> fromChanges,
        List<InventoryUpdateEntryMsg> toChanges)
    {
        var item = from.Find(row.InventoryObjectId)!;
        int itemId = item.ItemId;
        int enchant = item.EnchantLevel;
        int before = to.CountOf(itemId);

        bool stackable = item.Template.Stackable;

        if (!from.TryRemoveFromStack(item, (int)row.Count, out bool removedEntirely))
            return;

        if (removedEntirely)
            fromChanges.Add(InventoryMessages.RemoveRow(item, -1));
        else
            fromChanges.Add(InventoryMessages.ChangeRow(InventoryChange.Modify, item));

        // Mobius TradeList.doExchange hands over the piece itself, so it keeps its object id in the new bag.
        var received = stackable
            ? to.Add(itemId, (int)row.Count)
            : to.AddRestored(item.ObjectId, itemId, 1, enchant);
        int change = !stackable || before == 0 ? InventoryChange.Add : InventoryChange.Modify;
        toChanges.Add(InventoryMessages.ChangeRow(change, received));
    }

    void SendTradeStart(ZoneEntity viewer, int partnerId)
    {
        if (viewer.Session == null)
            return;
        if (!_byId.TryGetValue(partnerId, out var partner))
            return;
        NetBridge?.FanoutTradeStart([viewer.ObjectId], new TradeStartMsg
        {
            PartnerObjectId = partnerId,
            PartnerName = partner.Name
        });
    }

    void FanoutTradeOffer(ZoneTradeSession session, int actorId, TradeOfferUpdateMsg update)
    {
        foreach (int playerId in new[] { session.RequestorObjectId, session.PartnerObjectId })
        {
            if (!_byId.TryGetValue(playerId, out var entity) || entity.Session == null)
                continue;
            NetBridge?.FanoutTradeOfferUpdate([entity.ObjectId],
                new TradeOfferUpdateMsg
                {
                    IsOwn = playerId == actorId ? 1 : 0,
                    InventoryObjectId = update.InventoryObjectId,
                    ItemId = update.ItemId,
                    Count = update.Count,
                    EnchantLevel = update.EnchantLevel
                });
        }
    }

    void FanoutTradeConfirm(ZoneTradeSession session)
    {
        SendTradeConfirm(session.RequestorObjectId, session.RequestorConfirmed, session.PartnerConfirmed);
        SendTradeConfirm(session.PartnerObjectId, session.PartnerConfirmed, session.RequestorConfirmed);
    }

    void SendTradeConfirm(int viewerId, bool selfConfirmed, bool partnerConfirmed)
    {
        if (!_byId.TryGetValue(viewerId, out var entity) || entity.Session == null)
            return;
        NetBridge?.FanoutTradeConfirmState([viewerId], new TradeConfirmStateMsg
        {
            SelfConfirmed = selfConfirmed ? 1 : 0,
            PartnerConfirmed = partnerConfirmed ? 1 : 0
        });
    }

    void CancelTradeSession(ZoneTradeSession session) =>
        FinishTradeSession(session, exchanged: false);

    void FinishTradeSession(ZoneTradeSession session, bool exchanged)
    {
        int response = exchanged ? 1 : 0;
        foreach (int playerId in new[] { session.RequestorObjectId, session.PartnerObjectId })
        {
            if (_byId.TryGetValue(playerId, out var entity) && entity.Session != null)
                NetBridge?.FanoutTradeFinished([playerId], new TradeFinishedMsg
                {
                    Response = response
                });
        }

        UnbindTradeSession(session);
    }

    void QueueTradeAsk(ZoneEntity target, TradeAskMsg ask)
    {
        NetBridge?.FanoutTradeAsk([target.ObjectId], ask);
    }

    void QueueTradeRequestResult(ZoneEntity requestor, int response)
    {
        NetBridge?.FanoutTradeRequestResult([requestor.ObjectId],
            new TradeRequestResultMsg { Response = response });
    }

    void BindTradeSession(ZoneTradeSession session)
    {
        _tradeByPlayer[session.RequestorObjectId] = session;
        _tradeByPlayer[session.PartnerObjectId] = session;
    }

    void UnbindTradeSession(ZoneTradeSession session)
    {
        _tradeByPlayer.Remove(session.RequestorObjectId);
        _tradeByPlayer.Remove(session.PartnerObjectId);
    }

    /// <summary>
    /// An open trade window closes for both sides once the pair drifts out of <see cref="TradeProtocol.Distance"/>
    /// (walk-away, knock-back, teleport) — not only when the next add/confirm notices it.
    /// </summary>
    void TickTradeRange()
    {
        if (_tradeByPlayer.Count == 0)
            return;
        foreach (var session in _tradeByPlayer.Values.Distinct().ToList())
        {
            if (!TradeInRange(session.RequestorObjectId, session.PartnerObjectId))
                CancelTradeSession(session);
        }
    }

    /// <summary>
    /// Mobius <c>Player.isRequestExpired</c> / <c>onTransactionRequest</c>: a trade ask the partner never answers
    /// expires after <see cref="TradeProtocol.RequestTimeoutSeconds"/>, so the requestor is not blocked forever.
    /// The ask is dropped and the requestor is told with sysstring 119 ("$c1 has denied your request to trade."),
    /// which is what the retail client shows when the requestor's side runs out.
    /// </summary>
    void TickTradeAskExpiry(long now)
    {
        if (_pendingTradeAsk.Count == 0)
            return;
        foreach (var (targetId, pending) in _pendingTradeAsk.ToList())
        {
            if (pending.ExpiresUnixMs > now)
                continue;
            _pendingTradeAsk.Remove(targetId);
            if (!_byId.TryGetValue(targetId, out var targetEntity))
                continue;
            NotifyLine(pending.RequestorObjectId, SysMsgTradeRequestExpired, "Trade request timed out.", targetEntity.Name);
        }
    }

    /// <summary>Test hook: run the pending-ask expiry tick at a given time.</summary>
    internal void TickTradeAskExpiryForTests(long? now = null) => TickTradeAskExpiry(now ?? NowUnixMs());

    void CancelTradeIfOutOfRange(int objectId)
    {
        if (_tradeByPlayer.TryGetValue(objectId, out var session) &&
            !TradeInRange(session.RequestorObjectId, session.PartnerObjectId))
            CancelTradeSession(session);
    }

    internal void TickTradeRangeForTests() => TickTradeRange();

    bool TradeInRange(int objectIdA, int objectIdB)
    {
        if (!_byId.TryGetValue(objectIdA, out var a) || !_byId.TryGetValue(objectIdB, out var b))
            return false;
        return NpcHtmlProtocol.InRange(a.X, a.Y, a.Z, b.X, b.Y, b.Z, TradeProtocol.Distance);
    }
}

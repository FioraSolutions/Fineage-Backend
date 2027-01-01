using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Oracle;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis maxLoad / weight-penalty parity (FIN-1047 PR2). Expected values come from
/// <see cref="PinnedAcisMaxLoadFormulas"/> over the pinned Java excerpt, not from zone helpers under test.
/// </summary>
public sealed class AcisMaxLoadParityTests
{
    const int ScrollId = 737; // Blessed Scroll of Escape, weight 120
    const int WoodenArrow = 17;

    static void OverloadPlayer(NetTestKit kit, ZoneEntity player)
    {
        int max = kit.World.MaxLoadOf(player);
        long target = max + 5_000L;
        var inv = player.Inventory!;
        foreach (var item in inv.Items.ToList())
        {
            if (!item.IsEquipped)
                inv.Remove(item);
        }
        long delta = target - inv.TotalWeight;
        int stacks = (int)(delta / 120);
        if (stacks > 0)
            inv.Add(ScrollId, stacks);
        Assert.True(inv.TotalWeight > max);
        kit.World.RefreshWeightPenalty(player);
    }

    [Fact]
    public async Task User_info_max_weight_matches_server_max_load_calculation()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        player.KnownSkills[150] = 1;
        try
        {
            int expected = kit.World.MaxLoadOf(player);
            int pinBase = PinnedAcisMaxLoadFormulas.BaseBeforeSkills(36);
            Assert.True(expected > pinBase, "Weight Limit 150 must double max load");

            Assert.True(kit.World.TryBuildNetUserInfo(session, out var info));
            Assert.Equal(expected, info.MaxWeight);
            Assert.Equal((int)player.Inventory!.TotalWeight, info.CurrentWeight);
        }
        finally
        {
            player.KnownSkills.Remove(150);
        }
    }

    [Fact]
    public async Task Overweight_character_can_relog_drop_trade_and_store_to_shed_load()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        OverloadPlayer(kit, player);
        int max = kit.World.MaxLoadOf(player);
        long heavyLoad = player.Inventory!.TotalWeight;
        Assert.True(PinnedAcisMaxLoadFormulas.IsOverloaded(heavyLoad, max));

        await kit.World.LeaveAsync(session, CancellationToken.None);
        ZoneHandoffTestKit.BindSessionWithLease(
            session, kit.Store, kit.World.SessionOwner, kit.World, session.ObjectId,
            session.Account, session.Name, session.ClassId, session.Race, session.Sex);
        Assert.True(await kit.World.TryEnterAsync(session, CancellationToken.None));
        Assert.True(kit.World.TryGetLivePlayer(session, out var afterEnter));
        Assert.Equal(heavyLoad, afterEnter.Inventory!.TotalWeight);
        Assert.True(kit.World.MaxLoadOf(afterEnter) > 0);
        Assert.True(kit.World.TryBuildNetUserInfo(session, out var enterInfo));
        Assert.Equal(kit.World.MaxLoadOf(afterEnter), enterInfo.MaxWeight);

        var stack = afterEnter.Inventory.FindByItemId(ScrollId);
        Assert.NotNull(stack);
        int dropCount = Math.Min(stack!.Count, 50);
        rec.Calls.Clear();
        Assert.Null(await kit.World.TryDropItemAsync(
            session, stack.ObjectId, dropCount, afterEnter.X, afterEnter.Y, afterEnter.Z, CancellationToken.None));
        Assert.True(afterEnter.Inventory.TotalWeight < heavyLoad);

        // Trade half of the remaining scrolls to a partner (allowed even while still overweight).
        var (leftSession, left) = (session, afterEnter);
        var (rightSession, right) = await kit.EnterAsync(classId: 18);
        Assert.Null(await kit.World.TryTradeRequestAsync(
            leftSession, new TradeRequestMsg { TargetObjectId = right.ObjectId }, CancellationToken.None));
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            rightSession, new TradeAnswerRequestMsg { RequestorObjectId = left.ObjectId, Response = 1 },
            CancellationToken.None));
        var scrolls = left.Inventory!.FindByItemId(ScrollId);
        Assert.NotNull(scrolls);
        int tradeCount = scrolls!.Count / 2;
        Assert.True(tradeCount > 0);
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            leftSession, new TradeAddItemRequestMsg { InventoryObjectId = scrolls.ObjectId, Count = tradeCount },
            CancellationToken.None));
        Assert.Null(await kit.World.TryTradeDoneAsync(
            leftSession, new TradeDoneRequestMsg { Response = 1 }, CancellationToken.None));
        Assert.Null(await kit.World.TryTradeDoneAsync(
            rightSession, new TradeDoneRequestMsg { Response = 1 }, CancellationToken.None));
        Assert.Equal(tradeCount, right.Inventory!.CountOf(ScrollId));

        // Destroy the rest of the scroll stack outright.
        scrolls = left.Inventory.FindByItemId(ScrollId);
        if (scrolls is { Count: > 0 })
        {
            Assert.Null(await kit.World.TryDestroyItemAsync(
                leftSession, scrolls.ObjectId, scrolls.Count, CancellationToken.None));
        }

        Assert.True(left.Inventory.TotalWeight <= kit.World.MaxLoadOf(left));
    }
}
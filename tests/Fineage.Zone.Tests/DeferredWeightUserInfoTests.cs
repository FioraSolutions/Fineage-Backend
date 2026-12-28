using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.Rewards;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Deferred inventory persist must still deliver one weight-sync <see cref="UserInfoMsg"/> when the batch ends.
/// </summary>
public sealed class DeferredWeightUserInfoTests
{
    const int Quest277 = 277;
    const int TamilNpcId = 30576;
    const int GatekeeperStone = 1572;
    const int GatekeeperCharm = 1658;

    static List<object?[]> SelfUserInfos(NetBridgeRecorder rec, int objectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo))
            .Where(c => c[0] is IReadOnlyList<int> ids && ids.Contains(objectId))
            .ToList();

    static int ExpectedLoad(ZoneWorld world, ZoneEntity player) =>
        (int)Math.Clamp(ZoneWorld.CurrentLoadOf(player), 0, int.MaxValue);

    [Trait("Category", "Integration")]
    [Fact]
    public async Task Quest_step_gives_item_without_exp_sends_one_user_info_with_curr_weight()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var actor = await bench.EnterAsync(level: 15);
        actor.Player.Quests.Add(Quest277, QuestPhase.Started)
            .Replace(QuestPhase.Started, new Dictionary<string, string> { ["cond"] = "2" });
        actor.Inventory.Add(GatekeeperStone, 20);
        actor.Inventory.DiscardChanges();
        bench.World.SpawnQuestNpcNear(
            actor.Player,
            TalkingIsland.Villagers[0].NpcId,
            actor.Player.X,
            actor.Player.Y,
            actor.Player.Z,
            [TamilNpcId]);
        var tamil = bench.World.FindNpcByTemplate(TamilNpcId)!;
        actor.MoveTo(tamil.X, tamil.Y, tamil.Z);
        int loadBefore = ExpectedLoad(bench.World, actor.Player);

        bench.Rec.Calls.Clear();
        Assert.Null(await actor.QuestEvent(tamil.ObjectId, Quest277, ""));

        Assert.Equal(2, actor.Inventory.CountOf(GatekeeperCharm));
        int loadAfter = ExpectedLoad(bench.World, actor.Player);
        Assert.True(loadAfter > loadBefore);
        var userInfos = SelfUserInfos(bench.Rec, actor.ObjectId);
        Assert.Single(userInfos);
        Assert.Equal(loadAfter, ((UserInfoMsg)userInfos[0][1]!).CurrentWeight);
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task Quest_reward_with_item_and_exp_sends_one_user_info_with_weight_karma_and_exp()
    {
        const int QuestId = 998;
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var actor = await bench.EnterAsync("defweight", "DefWeight");
        var roxxy = TalkingIsland.Villagers[0];
        var bitz = TalkingIsland.Villagers[1];
        actor.MoveTo(roxxy.X, roxxy.Y, roxxy.Z);
        Assert.Null(await actor.QuestEvent(roxxy.ObjectId, QuestId, ""));
        Assert.Null(await actor.QuestEvent(roxxy.ObjectId, QuestId, "accept"));
        Assert.Null(await actor.QuestEvent(bitz.ObjectId, QuestId, "heard"));
        Assert.Null(await actor.QuestEvent(roxxy.ObjectId, QuestId, ""));

        const int karmaBefore = 5000;
        actor.Player.Karma = karmaBefore;
        long expBefore = actor.Player.Exp;
        int loadBefore = ExpectedLoad(bench.World, actor.Player);

        bench.Rec.Calls.Clear();
        Assert.Null(await actor.QuestEvent(roxxy.ObjectId, QuestId, "reward"));

        long rewardExp = actor.Player.Exp - expBefore;
        Assert.True(rewardExp > 0);
        int expectedKarma = karmaBefore - KarmaWashOffTests.LostForTest(karmaBefore, rewardExp, actor.Player.Level);
        Assert.Equal(expectedKarma, actor.Player.Karma);
        int loadAfter = ExpectedLoad(bench.World, actor.Player);
        Assert.True(loadAfter > loadBefore);

        var userInfos = SelfUserInfos(bench.Rec, actor.ObjectId);
        Assert.Single(userInfos);
        var sheet = (UserInfoMsg)userInfos[0][1]!;
        Assert.Equal(expectedKarma, sheet.Karma);
        Assert.Equal(actor.Player.Exp, sheet.Exp);
        Assert.Equal(loadAfter, sheet.CurrentWeight);
    }

    [Fact]
    public async Task Trade_settle_sends_user_info_with_new_curr_weight_for_each_player()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled);
        var (seller, sellerEntity) = await kit.EnterAsync(classId: 0);
        var (buyer, buyerEntity) = await kit.EnterAsync(classId: 1);
        const int adena = 57;
        Assert.Null(await kit.World.TryGiveItemAsync(buyer, adena, 500, default));
        var piece = sellerEntity.Inventory!.Items.First(item =>
            !item.IsEquipped && item.Template.CanDropTradeStore && !item.Template.Stackable);
        var stack = buyerEntity.Inventory!.Items.Single(item => item.ItemId == adena);

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller, new TradeRequestMsg { TargetObjectId = buyer.ObjectId }, default));
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer, new TradeAnswerRequestMsg { RequestorObjectId = sellerEntity.ObjectId, Response = 1 }, default));
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            seller, new TradeAddItemRequestMsg { InventoryObjectId = piece.ObjectId, Count = 1 }, default));
        Assert.Null(await kit.World.TryTradeAddItemAsync(
            buyer, new TradeAddItemRequestMsg { InventoryObjectId = stack.ObjectId, Count = 200 }, default));

        var rec = kit.Record();
        rec.Calls.Clear();
        Assert.Null(await kit.World.TryTradeDoneAsync(seller, new TradeDoneRequestMsg { Response = 1 }, default));
        Assert.Null(await kit.World.TryTradeDoneAsync(buyer, new TradeDoneRequestMsg { Response = 1 }, default));

        Assert.Single(SelfUserInfos(rec, sellerEntity.ObjectId));
        Assert.Equal(ExpectedLoad(kit.World, sellerEntity),
            ((UserInfoMsg)SelfUserInfos(rec, sellerEntity.ObjectId)[0][1]!).CurrentWeight);
        Assert.Single(SelfUserInfos(rec, buyerEntity.ObjectId));
        Assert.Equal(ExpectedLoad(kit.World, buyerEntity),
            ((UserInfoMsg)SelfUserInfos(rec, buyerEntity.ObjectId)[0][1]!).CurrentWeight);
    }

    [Fact]
    public async Task Mob_kill_level_up_and_karma_wash_sends_user_info_with_level_and_karma()
    {
        var (kit, mob, player) = await KarmaWashOffTests.SetupPlayerMobAsync(mobLevel: 24, playerLevel: 1);
        const int karmaBefore = 5000;
        player.Karma = karmaBefore;
        mob.DamageBy[player.ObjectId] = 500;
        int levelBefore = player.Level;
        var rec = kit.Record();

        kit.World.ApplyQuestKillReward(player, mob);

        Assert.True(player.Level > levelBefore);
        long killExp = KillRewardFormula.Round(
            KillRewardFormula.CalculateExpAndSp(
                1, 24, KarmaWashOffTests.MobExpForTest, KarmaWashOffTests.MobSpForTest, 500, 500,
                ZoneRewardSettings.MonsterExpMaxLevelDifference).Exp);
        int expectedKarma = karmaBefore - KarmaWashOffTests.LostForTest(karmaBefore, killExp, player.Level);
        Assert.Equal(expectedKarma, player.Karma);

        var userInfos = SelfUserInfos(rec, player.ObjectId);
        Assert.True(userInfos.Count >= 1);
        var sheet = (UserInfoMsg)userInfos[^1][1]!;
        Assert.Equal(player.Level, sheet.Level);
        Assert.Equal(expectedKarma, sheet.Karma);
    }
}
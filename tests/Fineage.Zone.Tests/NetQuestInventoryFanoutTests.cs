using Fineage.Game.Quests;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Quest bag writes must fan out InventoryUpdate via SaveInventory, not only when outcome.Items is populated.</summary>
[Trait("Category", "Integration")]
public sealed class NetQuestInventoryFanoutTests
{
    const int QuestId = 313;
    const int MushroomNpc = 30150;
    const int SporeSac = 1118;

    static void GrantQuestItem(NetTestKit kit, ZoneEntity player, int itemId, int count)
    {
        lock (kit.World)
        {
            player.Inventory!.Add(itemId, count);
            player.Inventory.DiscardChanges();
        }
    }

    static InventoryUpdateMsg LastInventory(NetBridgeRecorder rec) =>
        Assert.IsType<InventoryUpdateMsg>(rec.Of(nameof(IWorldEventPublisher.FanoutInventoryUpdate)).Last()[1]);

    [Fact]
    public async Task Quest_talk_hand_in_without_outcome_item_rows_still_publishes_inventory_update()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 25, level: 10);

        int npcObjectId = kit.World.SpawnQuestNpcNear(player, MushroomNpc, player.X, player.Y, player.Z, []);
        Assert.Null(await kit.World.TryQuestEventAsync(session, npcObjectId, QuestId, "30150-05", CancellationToken.None));
        player.Quests.Find(QuestId)!.Replace(QuestPhase.Started, new Dictionary<string, string> { ["cond"] = "2" });
        GrantQuestItem(kit, player, SporeSac, 10);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryQuestEventAsync(session, npcObjectId, QuestId, "", CancellationToken.None));

        var update = LastInventory(rec);
        Assert.Contains(update.Changes,
            row => row.ItemId == SporeSac && row.Change is InventoryChange.Remove or InventoryChange.Modify);
        Assert.Equal(0, player.Inventory!.CountOf(SporeSac));
    }

    [Fact]
    public async Task Quest_abort_strips_registered_items_and_publishes_inventory_update()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 25, level: 10);

        int npcObjectId = kit.World.SpawnQuestNpcNear(player, MushroomNpc, player.X, player.Y, player.Z, []);
        Assert.Null(await kit.World.TryQuestEventAsync(session, npcObjectId, QuestId, "30150-05", CancellationToken.None));
        GrantQuestItem(kit, player, SporeSac, 6);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryQuestAbortAsync(session, QuestId, CancellationToken.None));

        var update = LastInventory(rec);
        Assert.Contains(update.Changes, row => row.ItemId == SporeSac && row.Change == InventoryChange.Remove);
        Assert.Equal(0, player.Inventory!.CountOf(SporeSac));
        Assert.Null(player.Quests.Find(QuestId));
    }

    [Fact]
    public async Task Journal_only_quest_step_sends_no_inventory_update()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 25, level: 10);

        int npcObjectId = kit.World.SpawnQuestNpcNear(player, MushroomNpc, player.X, player.Y, player.Z, []);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryQuestEventAsync(session, npcObjectId, QuestId, "30150-05", CancellationToken.None));

        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutInventoryUpdate)));
        Assert.Equal(1, player.Quests.Find(QuestId)!.Cond);
    }
}
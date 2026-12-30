using Fineage.Game;
using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Login;
using Fineage.Game.Economy;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>Mobius ShortCuts on Net: register / delete persist per character and come back in ShortCutInit.</summary>
public sealed class ZoneShortcutTests
{
    static async Task<(ZoneWorld World, ZoneSession Session, ZoneEntity Player)> Enter(MemoryAccountStore store, int characterId, string account, string name)
    {
        var world = TestZoneWorld.Own(new ZoneWorld(
        loadTestCombat: LoadTestCombatSettings.Disabled,
        expertisePenalty: true,
        trainerSpLearn: true,
        accounts: store,
        ledgerJournal: new MemoryLedgerJournal()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(session, store, world.SessionOwner, world, characterId, account, name, HumanClasses.Fighter);
        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
        Assert.True(world.TryGetLivePlayer(session, out var player));
        return (world, session, player);
    }

    static (MemoryAccountStore Store, int CharacterId) NewCharacter()
    {
        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(store, ZoneHandoffTestKit.HandoffStore(store, ZoneHandoffTestKit.AllocateZoneId()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register("bar", "passpass1234").Ok);
        var created = login.CreateHuman("bar", "Hotbar", HumanClasses.Fighter);
        return (store, created.Value!.Id);
    }

    [Fact]
    public async Task Sit_stand_action_id_zero_registers_and_toggles_sitting()
    {
        var (store, id) = NewCharacter();
        var (world, session, player) = await Enter(store, id, "bar", "Hotbar");
        var reg = world.RegisterShortcut(session, StoredShortcut.TypeAction, 10, 0, 0);
        Assert.Null(reg.Error);
        Assert.Equal(0, reg.Register!.Id);
        Assert.Null(await world.TryCharacterActionAsync(session, ActionProtocol.SitStand, 0, CancellationToken.None));
        for (int i = 0; i < 20; i++)
            world.StepSimulation();
        Assert.True(player.Sitting);
    }

    [Fact]
    public async Task Skill_item_action_persist_across_relog()
    {
        var (store, id) = NewCharacter();
        var (world, session, player) = await Enter(store, id, "bar", "Hotbar");
        Assert.Contains(world.NetShortcutInit(session).Shortcuts, s => s.Type == StoredShortcut.TypeAction && s.Id == 0);

        var skill = player.KnownSkills.First();
        var potion = player.Inventory!.Add(1060, 5);

        // Client claims level 99: server stores the known level.
        var reg = world.RegisterShortcut(session, StoredShortcut.TypeSkill, 0, skill.Key, 99);
        Assert.Null(reg.Error);
        Assert.Equal(skill.Value, reg.Register!.Level);
        Assert.Null(world.RegisterShortcut(session, StoredShortcut.TypeItem, 1, potion.ObjectId, 0).Error);
        Assert.Null(world.RegisterShortcut(session, StoredShortcut.TypeAction, 14, 2, 0).Error); // page 1 slot 2
        // Overwrite + delete.
        Assert.Null(world.RegisterShortcut(session, StoredShortcut.TypeAction, 5, 0x10, 0).Error);
        var del = world.DeleteShortcut(session, 5);
        Assert.Equal(5, del.DeleteSlot);

        await world.LeaveAsync(session, CancellationToken.None);

        var (world2, session2, _) = await Enter(store, id, "bar", "Hotbar");
        var init = world2.NetShortcutInit(session2).Shortcuts;
        var skillRow = Assert.Single(init, s => s.Slot == 0);
        Assert.Equal((StoredShortcut.TypeSkill, skill.Key, skill.Value), (skillRow.Type, skillRow.Id, skillRow.Level));
        var itemRow = Assert.Single(init, s => s.Slot == 1);
        Assert.Equal((StoredShortcut.TypeItem, potion.ObjectId), (itemRow.Type, itemRow.Id));
        var actionRow = Assert.Single(init, s => s.Slot == 14);
        Assert.Equal((StoredShortcut.TypeAction, 2), (actionRow.Type, actionRow.Id));
        var saved = store.FindById("bar", id)!.Shortcuts!;
        Assert.Contains(saved, s => s.Page == 1 && s.Slot == 2);
    }

    [Fact]
    public async Task Rejects_unknown_skill_and_foreign_item_with_current_slot_state()
    {
        var (store, id) = NewCharacter();
        var (world, session, player) = await Enter(store, id, "bar", "Hotbar");

        var r1 = world.RegisterShortcut(session, StoredShortcut.TypeSkill, 4, 999_999, 1);
        Assert.NotNull(r1.Error);
        Assert.Equal(4, r1.DeleteSlot);

        var potion = player.Inventory!.Add(1060, 1);
        Assert.Null(world.RegisterShortcut(session, StoredShortcut.TypeItem, 4, potion.ObjectId, 0).Error);
        var r2 = world.RegisterShortcut(session, StoredShortcut.TypeItem, 4, 1, 0);
        Assert.NotNull(r2.Error);
        Assert.Equal(potion.ObjectId, r2.Register!.Id); // client rolls back to the saved slot

        Assert.NotNull(world.RegisterShortcut(session, StoredShortcut.TypeAction, 120, 2, 0).Error);
        Assert.NotNull(world.RegisterShortcut(session, 9, 0, 2, 0).Error);
    }

    [Fact]
    public async Task Item_shortcut_dropped_on_relog_when_item_is_gone()
    {
        var (store, id) = NewCharacter();
        var (world, session, player) = await Enter(store, id, "bar", "Hotbar");
        var potion = player.Inventory!.Add(1060, 1);
        Assert.Null(world.RegisterShortcut(session, StoredShortcut.TypeItem, 2, potion.ObjectId, 0).Error);
        player.Inventory.Remove(potion);
        await world.LeaveAsync(session, CancellationToken.None);

        var (world2, session2, _) = await Enter(store, id, "bar", "Hotbar");
        var init = world2.NetShortcutInit(session2).Shortcuts;
        Assert.DoesNotContain(init, s => s.Slot == 2);
        Assert.Contains(init, s => s.Type == StoredShortcut.TypeAction && s.Id == 0);
        Assert.DoesNotContain(store.FindById("bar", id)!.Shortcuts!, s => s.Slot == 2);
    }

    [Fact]
    public async Task Soulshot_item_shortcut_rebinds_after_stack_object_id_churn()
    {
        const int soulshot = 1835;
        var (store, id) = NewCharacter();
        var (world, session, player) = await Enter(store, id, "bar", "Hotbar");
        var stack = player.Inventory!.Add(soulshot, 100);
        Assert.Null(world.RegisterShortcut(session, StoredShortcut.TypeItem, 0, stack.ObjectId, 0).Error);
        var saved = Assert.Single(store.FindById("bar", id)!.Shortcuts!, s => s.Slot == 0 && s.Type == StoredShortcut.TypeItem);
        Assert.Equal(soulshot, saved.Level); // itemId persisted for remap
        player.Inventory.Remove(stack); // empties the stack → new objectId on restock
        var restocked = player.Inventory.Add(soulshot, 50);
        Assert.NotEqual(stack.ObjectId, restocked.ObjectId);
        await world.LeaveAsync(session, CancellationToken.None);

        var (world2, session2, _) = await Enter(store, id, "bar", "Hotbar");
        var init = Assert.Single(world2.NetShortcutInit(session2).Shortcuts, s => s.Slot == 0);
        Assert.Equal(StoredShortcut.TypeItem, init.Type);
        Assert.Equal(restocked.ObjectId, init.Id);
        Assert.Equal(soulshot, init.Level);
    }

    [Fact]
    public void Json_store_roundtrips_shortcuts_through_snapshot()
    {
        var (store, id) = NewCharacter();
        Assert.True(store.TryReplaceShortcuts("bar", id, default, [
            new StoredShortcut(0, 0, StoredShortcut.TypeSkill, 3, 1),
            new StoredShortcut(11, 4, StoredShortcut.TypeAction, 2, 0)
        ]));
        Assert.False(store.TryReplaceShortcuts("bar", id, default, [new StoredShortcut(12, 0, 1, 1, 0)]));
        Assert.False(store.TryReplaceShortcuts("bar", id, default, [new StoredShortcut(0, 0, 3, 1, 0), new StoredShortcut(0, 0, 3, 2, 0)]));

        var reloaded = MemoryAccountStore.FromSnapshot(store.ExportSnapshot());
        var rows = reloaded.FindById("bar", id)!.Shortcuts!;
        Assert.Equal(2, rows.Count);
        Assert.Equal(59, rows[1].WorldSlot);
    }
}

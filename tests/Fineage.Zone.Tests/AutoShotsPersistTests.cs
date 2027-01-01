using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Zone.Inventory;
using Fineage.Zone.Olympiad;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

public sealed class AutoShotsPersistTests
{
    const int Soulshot = 1835;
    const int Spiritshot = 2509;
    const int Adena = 57;
    static readonly CancellationToken Ct = CancellationToken.None;
    static readonly DateTimeOffset Evening = new(2026, 10, 28, 18, 30, 0, TimeSpan.Zero);

    static List<(int ItemId, bool Enabled)> AutoSoulShotPackets(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutAutoSoulShot))
            .Select(args => ((int)args[1]!, (bool)args[2]!))
            .ToList();

    static async Task<(WorldBench Bench, BenchPlayer Player)> BenchWithWeaponAsync()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync("autoshot", "Shooter");
        var bag = player.Inventory;
        if (bag.GetEquipped(PaperdollSlot.RHand)?.Template.Soulshots is not > 0)
            bag.Equip(bag.Add(219));
        bag.Add(Soulshot, 200);
        bag.Add(Spiritshot, 200);
        return (bench, player);
    }

    [Fact]
    public async Task AutoShots_persist_relog_and_enter_fans_out_enabled_packets()
    {
        var (bench, player) = await BenchWithWeaponAsync();
        Assert.Null(await bench.World.TryAutoSoulShotAsync(player.Session, Soulshot, true, Ct));
        Assert.Null(await bench.World.TryAutoSoulShotAsync(player.Session, Spiritshot, true, Ct));
        Assert.Contains(Soulshot, player.Player.AutoShots);
        Assert.Contains(Spiritshot, player.Player.AutoShots);

        await bench.World.LeaveAsync(player.Session, Ct);

        var saved = player.SavedRecord().AutoShotItemIds!;
        Assert.Contains(Soulshot, saved);
        Assert.Contains(Spiritshot, saved);

        var relog = await bench.EnterAsync("autoshot", "Shooter", clearRecorder: false);
        Assert.Equal(player.Ticket.CharacterId, relog.Ticket.CharacterId);
        Assert.Contains(Soulshot, relog.Player.AutoShots);
        Assert.Contains(Spiritshot, relog.Player.AutoShots);

        bench.Rec.Calls.Clear();
        bench.World.NetEnterWorldTutorial(relog.Session);
        var packets = AutoSoulShotPackets(bench.Rec);
        Assert.Contains((Soulshot, true), packets);
        Assert.Contains((Spiritshot, true), packets);
    }

    [Fact]
    public async Task AutoShots_prune_missing_item_on_enter_and_persist()
    {
        var (bench, player) = await BenchWithWeaponAsync();
        Assert.Null(await bench.World.TryAutoSoulShotAsync(player.Session, Soulshot, true, Ct));
        player.Inventory.Remove(player.Inventory.FindByItemId(Soulshot)!);

        bench.World.NetEnterWorldRestoreAutoShots(player.Session);

        Assert.DoesNotContain(Soulshot, player.Player.AutoShots);
        Assert.DoesNotContain(player.SavedRecord().AutoShotItemIds ?? [], id => id == Soulshot);
    }

    [Fact]
    public async Task AutoShots_prune_invalid_item_id_on_enter_and_persist()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var player = await bench.EnterAsync("invalid", "Bad");
        Assert.True(bench.Store.TryReplaceAutoShots(player.Ticket.Account, player.Ticket.CharacterId, default, [Adena]));
        await bench.World.LeaveAsync(player.Session, Ct);

        var relog = await bench.EnterAsync("invalid", "Bad");
        bench.Rec.Calls.Clear();
        bench.World.NetEnterWorldRestoreAutoShots(relog.Session);

        Assert.DoesNotContain(Adena, relog.Player.AutoShots);
        Assert.DoesNotContain(relog.SavedRecord().AutoShotItemIds ?? [], id => id == Adena);
        Assert.DoesNotContain(AutoSoulShotPackets(bench.Rec), p => p.ItemId == Adena);
    }

    [Fact]
    public async Task Olympiad_entry_clears_auto_shots_and_persists_empty()
    {
        var clock = new MutableClock { Now = Evening };
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            olympiadSettings: new OlympiadSettings { ClassedMin = 2, WaitSeconds = 5 });
        var one = await bench.EnterAsync("arena1", "One", classId: 88, level: 78);
        var two = await bench.EnterAsync("arena2", "Two", classId: 88, level: 78);
        var bag = one.Inventory;
        if (bag.GetEquipped(PaperdollSlot.RHand)?.Template.Soulshots is not > 0)
            bag.Equip(bag.Add(219));
        bag.Add(Soulshot, 50);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(one.Session, Soulshot, true, Ct));
        bench.World.TrySetNoble(one.ObjectId, true);
        bench.World.TrySetNoble(two.ObjectId, true);
        Assert.Null(await bench.World.TryOlympiadRegisterAsync(one.Session, new OlympiadRegisterRequestMsg { Classed = 1 }, Ct));
        Assert.Null(await bench.World.TryOlympiadRegisterAsync(two.Session, new OlympiadRegisterRequestMsg { Classed = 1 }, Ct));
        clock.Now = Evening.AddSeconds(61);
        await bench.World.AdvanceOlympiadAsync(Ct);
        clock.Now = clock.Now.AddSeconds(5);
        await bench.World.AdvanceOlympiadAsync(Ct);
        Assert.True(bench.World.InOlympiadArena(one.ObjectId));
        Assert.DoesNotContain(Soulshot, one.Player.AutoShots);
        var stored = one.SavedRecord().AutoShotItemIds;
        Assert.True(stored is null or { Count: 0 });
    }

    [Fact]
    public void Json_store_roundtrips_auto_shots_through_snapshot()
    {
        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(
            store,
            ZoneHandoffTestKit.HandoffStore(store, ZoneHandoffTestKit.AllocateZoneId()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register("autost", "passpass1234").Ok);
        var created = login.CreateHuman("autost", "Aria", HumanClasses.Fighter);
        int id = created.Value!.Id;
        Assert.True(store.TryReplaceAutoShots("autost", id, default, [Soulshot, Spiritshot]));
        Assert.False(store.TryReplaceAutoShots("autost", id, default, [0]));
        Assert.False(store.TryReplaceAutoShots("autost", id, default, [Soulshot, Soulshot]));

        var reloaded = MemoryAccountStore.FromSnapshot(store.ExportSnapshot());
        var rows = reloaded.FindById("autost", id)!.AutoShotItemIds!;
        Assert.Equal([Soulshot, Spiritshot], rows);
    }

    [Fact]
    public void TryReplaceAutoShots_honors_session_fence()
    {
        var store = MemoryAccountStore.InMemory();
        var created = Character(store, "fence", "Finn");
        AccountSessionFence lease = AccountSessionLeaseTestKit.AcquireLease(store, created.Account, created.Id);
        Assert.True(store.TryReplaceAutoShots(created.Account, created.Id, lease, [Soulshot]));
        var stale = new AccountSessionFence(Guid.NewGuid(), lease.Generation);
        Assert.False(store.TryReplaceAutoShots(created.Account, created.Id, stale, [Spiritshot]));
        Assert.Equal([Soulshot], store.FindById(created.Account, created.Id)!.AutoShotItemIds!);
    }

    static ZoneSession BoundSession(CharacterRecord created, MemoryAccountStore store)
    {
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, created.Account, created.Id);
        var session = new ZoneSession();
        session.BindAuth(created.Id, created.Account, created.Name, created.ClassId, fence);
        return session;
    }

    static CharacterRecord Character(MemoryAccountStore store, string account, string name)
    {
        var login = new LoginService(
            store,
            ZoneHandoffTestKit.HandoffStore(store, ZoneHandoffTestKit.AllocateZoneId()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "secretsecret1").Ok);
        var ticket = login.Play(account, "secretsecret1", name, HumanClasses.Fighter).Value!;
        return store.FindById(ticket.Account, ticket.CharacterId)!;
    }

}
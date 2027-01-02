using Fineage.Game;
using Fineage.Zone.FourSepulchers;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 Four Sepulchers zone wiring (#1734 PR10).</summary>
public sealed class FourSepulchersMechanicsTests
{
    const int Manager = 31_921;
    const int Gatekeeper = 31_925;
    static readonly DateTimeOffset EntryClock = new(2027, 6, 1, 12, 3, 0, TimeSpan.Zero);
    static readonly DateTimeOffset AttackClock = EntryClock.AddMinutes(6);

    static WorldBench Bench(FourSepulchersManager? mgr = null) =>
        new(LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, clock: () => EntryClock,
            fourSepulchers: mgr);

    static async Task FormPartyOfFourAsync(BenchPlayer leader, BenchPlayer m2, BenchPlayer m3, BenchPlayer m4)
    {
        foreach (var mate in new[] { m2, m3, m4 })
        {
            Assert.Null(await leader.World.TryPartyInviteAsync(leader.Session, mate.Player.ObjectId, 0, default));
            Assert.Null(await mate.World.TryPartyAnswerAsync(mate.Session, leader.Player.ObjectId, 1, default));
        }
    }

    static async Task GivePassesAsync(params BenchPlayer[] members)
    {
        foreach (var member in members)
            Assert.Null(await member.World.TryGiveItemAsync(member.Session, FourSepulchersCatalog.EntrancePassItemId, 1,
                default));
    }

    [Fact]
    public async Task World_applies_entry_teleport_and_pass_consumption()
    {
        var mgr = new FourSepulchersManager(jitter: new Random(0));
        mgr.ForcePhase(FourSepulchersPhase.Entry);
        using var bench = Bench(mgr);
        var leader = await bench.EnterAsync(level: 76);
        var m2 = await bench.EnterAsync(level: 76);
        var m3 = await bench.EnterAsync(level: 76);
        var m4 = await bench.EnterAsync(level: 76);
        await FormPartyOfFourAsync(leader, m2, m3, m4);
        await GivePassesAsync(leader, m2, m3, m4);

        var manager = bench.World.SpawnFolkNpc(Manager, leader.Player.X + 10, leader.Player.Y, leader.Player.Z);
        Assert.Null(await leader.Talk(manager.ObjectId));

        Assert.Equal(0, leader.Player.Inventory!.CountOf(FourSepulchersCatalog.EntrancePassItemId));
        Assert.True(mgr.Hall(Manager).Occupied);
        var (hx, _, _) = FourSepulchersCatalog.HallRoom1Spawn(0);
        Assert.InRange(leader.Player.X, hx - FourSepulchersSettings.EntryTeleportJitter - 1,
            hx + FourSepulchersSettings.EntryTeleportJitter + 1);
    }

    [Fact]
    public void Hourly_tick_expels_players_on_cooldown()
    {
        var mgr = new FourSepulchersManager();
        mgr.ForcePhase(FourSepulchersPhase.Attack);
        mgr.CommitEntry(Manager, [42]);
        using var bench = Bench(mgr);
        bench.World.AdvanceFourSepulchersPhase(EntryClock.AddMinutes(52));
        Assert.False(mgr.Hall(Manager).Occupied);
    }

    [Fact]
    public async Task Open_gate_applies_chapel_key_removal_and_advances_room()
    {
        var mgr = new FourSepulchersManager(jitter: new Random(0));
        mgr.ForcePhase(FourSepulchersPhase.Entry);
        using var bench = Bench(mgr);
        var leader = await bench.EnterAsync(level: 76);
        var m2 = await bench.EnterAsync(level: 76);
        var m3 = await bench.EnterAsync(level: 76);
        var m4 = await bench.EnterAsync(level: 76);
        await FormPartyOfFourAsync(leader, m2, m3, m4);
        await GivePassesAsync(leader, m2, m3, m4);

        var manager = bench.World.SpawnFolkNpc(Manager, leader.Player.X + 10, leader.Player.Y, leader.Player.Z);
        Assert.Null(await leader.Talk(manager.ObjectId));
        bench.World.AdvanceFourSepulchersPhase(AttackClock);

        Assert.Null(await leader.World.TryGiveItemAsync(leader.Session, FourSepulchersCatalog.ChapelKeyItemId, 1,
            default));
        var gatekeeper = bench.World.SpawnFolkNpc(Gatekeeper, leader.Player.X + 10, leader.Player.Y, leader.Player.Z);
        Assert.Null(await leader.Talk(gatekeeper.ObjectId));
        Assert.Null(await leader.BypassAsync(gatekeeper.ObjectId, "open_gate"));

        Assert.Equal(0, leader.Player.Inventory!.CountOf(FourSepulchersCatalog.ChapelKeyItemId));
        Assert.Equal(1, mgr.Hall(Manager).CurrentRoom);
    }
}
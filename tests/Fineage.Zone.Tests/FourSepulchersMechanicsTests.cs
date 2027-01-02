using Fineage.Game;
using Fineage.Zone.FourSepulchers;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 Four Sepulchers zone wiring (#1734 PR10).</summary>
public sealed class FourSepulchersMechanicsTests
{
    const int Manager = 31_921;
    static readonly DateTimeOffset EntryClock = new(2027, 6, 1, 12, 3, 0, TimeSpan.Zero);

    static WorldBench Bench(FourSepulchersManager? mgr = null) =>
        new(LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, clock: () => EntryClock,
            fourSepulchers: mgr);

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
        bench.World.RunOnWorldThread(() =>
        {
            Assert.Null(bench.World.TryGiveItemAsync(leader.Session, FourSepulchersCatalog.EntrancePassItemId, 1,
                default).GetAwaiter().GetResult());
            Assert.Null(bench.World.TryGiveItemAsync(m2.Session, FourSepulchersCatalog.EntrancePassItemId, 1,
                default).GetAwaiter().GetResult());
            Assert.Null(bench.World.TryGiveItemAsync(m3.Session, FourSepulchersCatalog.EntrancePassItemId, 1,
                default).GetAwaiter().GetResult());
            Assert.Null(bench.World.TryGiveItemAsync(m4.Session, FourSepulchersCatalog.EntrancePassItemId, 1,
                default).GetAwaiter().GetResult());
            var effects = mgr.CommitEntry(Manager,
                [leader.Player.ObjectId, m2.Player.ObjectId, m3.Player.ObjectId, m4.Player.ObjectId]);
            bench.World.ApplyFourSepulchersEffectsForTests(effects);
        });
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
    public void Open_gate_applies_chapel_key_removal_and_advances_room()
    {
        var mgr = new FourSepulchersManager();
        mgr.ForcePhase(FourSepulchersPhase.Attack);
        using var bench = Bench(mgr);
        var playerKit = bench.EnterAsync(level: 76).GetAwaiter().GetResult();
        bench.World.RunOnWorldThread(() =>
        {
            Assert.Null(bench.World.TryGiveItemAsync(playerKit.Session, FourSepulchersCatalog.ChapelKeyItemId, 1,
                default).GetAwaiter().GetResult());
            mgr.CommitEntry(Manager, [playerKit.Player.ObjectId]);
            bench.World.ApplyFourSepulchersEffectsForTests(
                mgr.CommitOpenGate(31_925, [playerKit.Player.ObjectId]));
        });
        Assert.Equal(0, playerKit.Player.Inventory!.CountOf(FourSepulchersCatalog.ChapelKeyItemId));
        Assert.Equal(1, mgr.Hall(Manager).CurrentRoom);
    }
}
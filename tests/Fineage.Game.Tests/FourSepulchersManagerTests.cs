using Fineage.Zone.FourSepulchers;
using Xunit;

namespace Fineage.Game.Tests;

/// <summary>aCis Interlude C6 Four Sepulchers manager rules (#1734 PR10).</summary>
public sealed class FourSepulchersManagerTests
{
    const int Manager = 31_921;
    static readonly DateTimeOffset EntryHour = new(2027, 1, 2, 4, 2, 0, TimeSpan.Zero);
    static readonly DateTimeOffset AttackHour = new(2027, 1, 2, 4, 25, 0, TimeSpan.Zero);
    static readonly DateTimeOffset CooldownHour = new(2027, 1, 2, 4, 58, 0, TimeSpan.Zero);

    static FourSepulchersPartyMemberSnapshot M(int id, int pass = 1, int key = 0, bool dead = false, bool range = true) =>
        new(id, dead, range, pass, key);

    [Fact]
    public void Phase_sync_emits_cooldown_expulsions()
    {
        var mgr = new FourSepulchersManager(jitter: new Random(1));
        mgr.ForcePhase(FourSepulchersPhase.Attack);
        mgr.CommitEntry(Manager, [1, 2, 3, 4]);
        var effects = mgr.SyncPhase(CooldownHour);
        Assert.Contains(effects, e => e.Kind == FourSepulchersEffectKind.TeleportMember && e.Teleport.ObjectId == 1);
        Assert.Contains(effects, e => e.Kind == FourSepulchersEffectKind.CloseAllDoors);
        Assert.False(mgr.Hall(Manager).Occupied);
    }

    [Fact]
    public void Entry_requires_party_pass_and_open_hall()
    {
        var mgr = new FourSepulchersManager();
        mgr.ForcePhase(FourSepulchersPhase.Entry);
        Assert.Equal(FourSepulchersEntryFailure.PartyTooSmall,
            mgr.ValidateEntry(Manager, 1, [M(1), M(2)]));
        Assert.Equal(FourSepulchersEntryFailure.MemberMissingPass,
            mgr.ValidateEntry(Manager, 1, [M(1, pass: 0), M(2), M(3), M(4)]));
        Assert.Equal(FourSepulchersEntryFailure.None,
            mgr.ValidateEntry(Manager, 1, [M(1), M(2), M(3), M(4)]));
        mgr.CommitEntry(Manager, [1, 2, 3, 4]);
        Assert.Equal(FourSepulchersEntryFailure.HallFull,
            mgr.ValidateEntry(Manager, 5, [M(5), M(6), M(7), M(8)]));
    }

    [Fact]
    public void Entry_not_allowed_outside_entry_phase()
    {
        var mgr = new FourSepulchersManager();
        mgr.ForcePhase(FourSepulchersPhase.Attack);
        Assert.Equal(FourSepulchersEntryFailure.NotEntryPhase,
            mgr.ValidateEntry(Manager, 1, [M(1), M(2), M(3), M(4)]));
    }

    [Fact]
    public void Commit_entry_consumes_pass_and_teleports()
    {
        var mgr = new FourSepulchersManager(jitter: new Random(0));
        mgr.ForcePhase(FourSepulchersPhase.Entry);
        var effects = mgr.CommitEntry(Manager, [10, 11, 12, 13]);
        Assert.Equal(4, effects.Count(e => e.Kind == FourSepulchersEffectKind.ConsumePass));
        Assert.Contains(effects, e => e.Kind == FourSepulchersEffectKind.TeleportMember && e.Teleport.ObjectId == 10);
        Assert.True(mgr.Hall(Manager).Occupied);
    }

    [Fact]
    public void Wave_clear_spawns_key_box_then_chapel_key_progression()
    {
        var mgr = new FourSepulchersManager();
        mgr.ForcePhase(FourSepulchersPhase.Attack);
        mgr.CommitEntry(Manager, [1, 2, 3, 4]);
        mgr.RegisterWaveMob(Manager, 100);
        var spawnBox = mgr.OnWaveMobKilled(Manager, 100);
        Assert.Single(spawnBox, e => e.Kind == FourSepulchersEffectKind.SpawnKeyBox);
        var key = mgr.OnKeyBoxGranted(Manager, 500, 1);
        Assert.Contains(key, e => e.Kind == FourSepulchersEffectKind.GiveChapelKey);
    }

    [Fact]
    public void Gatekeeper_requires_chapel_key_and_advances_to_halisha()
    {
        var mgr = new FourSepulchersManager();
        mgr.ForcePhase(FourSepulchersPhase.Attack, shadowLayoutIndex: 0);
        mgr.CommitEntry(Manager, [1, 2, 3, 4]);
        const int finalGate = 31_929;
        for (int gk = 31_925; gk <= finalGate; gk++)
        {
            Assert.Equal(FourSepulchersEntryFailure.MemberMissingChapelKey,
                mgr.ValidateOpenGate(gk, [M(1, pass: 0, key: 0)]));
            var open = mgr.CommitOpenGate(gk, [1]);
            Assert.Contains(open, e => e.Kind == FourSepulchersEffectKind.OpenDoor);
            if (gk == finalGate)
                Assert.Contains(open, e => e.Kind == FourSepulchersEffectKind.SpawnHalisha);
        }

        Assert.True(mgr.Hall(Manager).HalishaSpawned);
    }

    [Fact]
    public void Halisha_kill_marks_cleared_and_spawns_wigoth()
    {
        var mgr = new FourSepulchersManager();
        mgr.ForcePhase(FourSepulchersPhase.Attack);
        mgr.CommitEntry(Manager, [1, 2, 3, 4]);
        mgr.NoteHalishaObject(Manager, 900);
        var effects = mgr.OnHalishaKilled(Manager, 900, 1, 2, 3);
        Assert.Contains(effects, e => e.Kind == FourSepulchersEffectKind.SpawnWigoth);
        Assert.True(mgr.Hall(Manager).Cleared);
    }
}
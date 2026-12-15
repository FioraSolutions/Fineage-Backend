using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius refusal contract while running: <c>Player.checkUseMagicConditions</c> (Player.java:8194) and
/// <c>Creature.checkDoCastConditions</c> (Creature.java:1918) refuse with SystemMessage +
/// <c>ActionFailed</c> ONLY. No packet touches movement: the server pawn keeps its timed move to the
/// same destination, and no <c>MoveState</c> is re-sent (retail never re-sends it). The coded error
/// returned here is the ActionFailed equivalent — <c>CombatPacketHandler.OnUseSkillAsync</c> sends it
/// to the client as <c>Reject</c>. These tests pin exactly that: for every refusal cause, the running
/// pawn is still active toward the unchanged destination AND reached it under real simulation steps,
/// and the refusal produced NO new MoveState for the owner.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetSkillRefusalMoveResyncTests
{
    const int MobId = 9_300_080;
    const int MortalBlow = 16;   // DAGGER condition (wrong weapon)
    const int SonicFocus = 8;    // self FocusEnergy, cap 7
    const int HolyStrike = 49;   // <target race="UNDEAD"/> condition

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["resync"] = new("resync", true,
            [
                new SpawnNpcDefinition(MobId, 90_001, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 50_000, 1f, 1f, 60, 0, "", "Monster", Level: 1, AttackRange: 40, AttackSpeed: 253,
                    Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [], Lethalable: true)
            ])
        });

    sealed class Fixture : IDisposable
    {
        public required NetTestKit Kit;
        public required MutableClock Clock;
        public required ManualSimulationDriver Driver;
        public required ZoneSession Session;
        public required ZoneEntity Player;
        public required NetBridgeRecorder Rec;

        public void Dispose() => Kit.Dispose();
    }

    static async Task<Fixture> SetupAsync()
    {
        var clock = new MutableClock { Now = ManualSimulationDriver.FixedStartUtc };
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "resync", new GeoEngine(), clock: () => clock.Now);
        var driver = new ManualSimulationDriver(kit.World, clock);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 80);
        player.KnownSkills[MortalBlow] = 1;
        player.KnownSkills[SonicFocus] = 7;
        player.KnownSkills[HolyStrike] = 1;
        player.CurMp = player.MaxMp = 2000;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        return new Fixture { Kit = kit, Clock = clock, Driver = driver, Session = session, Player = player, Rec = rec };
    }

    /// <summary>
    /// Put the server pawn mid-run the production way (<c>TryMoveAsync</c> → StartTimedMove, which is
    /// what registers the pawn in the Moving set the movement stage collects), then clear the move log.
    /// </summary>
    static async Task StartRunAsync(Fixture f)
    {
        var player = f.Player;
        player.Running = true;
        Assert.Null(await f.Kit.World.TryMoveAsync(f.Session, player.X + 5000, player.Y, player.Z, CancellationToken.None));
        Assert.True(player.MoveActive);
        Assert.Equal(player.X + 5000, player.MoveDestX);
        lock (f.Rec.Calls)
            f.Rec.Calls.Clear();
    }

    /// <summary>
    /// The refusal contract while running: coded refusal (the ActionFailed equivalent the handler sends
    /// as Reject), server pawn still active toward the unchanged destination, NO new MoveState for the
    /// owner (retail re-sends nothing), and the leg really completes under simulation steps.
    /// </summary>
    static async Task AssertRefusalLeavesRunUntouchedAsync(
        Fixture f, int skillId, int targetId, string expectedCode)
    {
        var player = f.Player;
        int destX = player.MoveDestX, destY = player.MoveDestY, destZ = player.MoveDestZ;

        Assert.Equal(expectedCode,
            await f.Kit.World.TrySkillUseAsync(f.Session, skillId, targetId, CancellationToken.None));

        Assert.True(player.MoveActive);
        Assert.Equal(destX, player.MoveDestX);
        Assert.Equal(destY, player.MoveDestY);
        Assert.Equal(destZ, player.MoveDestZ);
        Assert.Empty(MoveVisibilityMailbox.MovesFor(f.Rec, player.ObjectId, player.ObjectId));

        // The leg continues to the same destination: 120 s of simulation steps (200 ms each).
        f.Driver.Advance(TimeSpan.FromSeconds(120));
        Assert.False(player.MoveActive);
        Assert.Equal(destX, player.X);
        Assert.Equal(destY, player.Y);
        Assert.Equal(destZ, player.Z);
    }

    [Fact]
    public async Task Refusal_at_max_force_charges_leaves_run_untouched()
    {
        using var f = await SetupAsync();
        f.Player.ForceCharges = 7;
        await StartRunAsync(f);

        await AssertRefusalLeavesRunUntouchedAsync(f, SonicFocus, f.Player.ObjectId, SkillProtocol.UnsuitableTerms);
    }

    [Fact]
    public async Task Refusal_on_reuse_leaves_run_untouched()
    {
        using var f = await SetupAsync();
        f.Player.SkillReuseUntilMs[MortalBlow] = f.Driver.WallUnixMs + 60_000;
        await StartRunAsync(f);

        await AssertRefusalLeavesRunUntouchedAsync(f, MortalBlow, MobId, SkillProtocol.Reuse);
    }

    [Fact]
    public async Task Refusal_on_low_mp_leaves_run_untouched()
    {
        using var f = await SetupAsync();
        f.Player.CurMp = 0;
        await StartRunAsync(f);

        await AssertRefusalLeavesRunUntouchedAsync(f, MortalBlow, MobId, SkillProtocol.Mp);
    }

    [Fact]
    public async Task Refusal_on_wrong_weapon_leaves_run_untouched()
    {
        using var f = await SetupAsync();
        var bag = f.Player.Inventory!;
        if (bag.GetEquipped(PaperdollSlot.RHand) is { } w && w.Template.WeaponType == WeaponType.Dagger)
            bag.Equip(bag.Add(1)); // Short Sword — Mortal Blow wants a dagger
        await StartRunAsync(f);

        await AssertRefusalLeavesRunUntouchedAsync(f, MortalBlow, MobId, SkillProtocol.UnsuitableTerms);
    }

    [Fact]
    public async Task Refusal_on_target_condition_leaves_run_untouched()
    {
        using var f = await SetupAsync();
        await StartRunAsync(f);

        // Holy Strike is an UNDEAD-target skill; the mob is a living humanoid → SysMsg 113.
        await AssertRefusalLeavesRunUntouchedAsync(f, HolyStrike, MobId, SkillProtocol.UnsuitableTerms);
    }

    [Fact]
    public async Task Successful_cast_while_running_still_stops_the_pawn()
    {
        using var f = await SetupAsync();
        f.Player.Inventory!.Equip(f.Player.Inventory.Add(10)); // Dagger — Mortal Blow may cast
        await StartRunAsync(f);

        Assert.Null(await f.Kit.World.TrySkillUseAsync(f.Session, MortalBlow, MobId, CancellationToken.None));

        // A started cast stops the pawn through StopForCast (MagicSkillUse path) — the exact opposite
        // of a refusal: the stop is the start, never the press and never the refusal.
        Assert.False(f.Player.MoveActive);
    }

    [Fact]
    public async Task Refusal_while_standing_sends_no_move_state()
    {
        using var f = await SetupAsync();
        f.Player.ForceCharges = 7;
        f.Player.MoveActive = false;
        lock (f.Rec.Calls)
            f.Rec.Calls.Clear();

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await f.Kit.World.TrySkillUseAsync(f.Session, SonicFocus, f.Player.ObjectId, CancellationToken.None));
        Assert.False(f.Player.MoveActive);
        Assert.Empty(MoveVisibilityMailbox.MovesFor(f.Rec, f.Player.ObjectId, f.Player.ObjectId));
    }
}

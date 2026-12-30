using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Panel → wire SocialAction translation (Mobius CT_0_Interlude <c>RequestActionUse</c> lines 529–598), the
/// <c>canMakeSocialAction</c> gate, and the 2500 ms <c>sitDown</c>/<c>standUp</c> lock (<c>SitDownTask</c>/<c>StandUpTask</c>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class SocialActionAndSitLockTests
{
    static (NetTestKit Kit, NetBridgeRecorder Rec) KitWithBridge()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, rec);
    }

    [Theory]
    [InlineData(12, 2)]  // Greeting
    [InlineData(13, 3)]  // Victory
    [InlineData(14, 4)]  // Advance
    [InlineData(24, 6)]  // Yes
    [InlineData(25, 5)]  // No
    [InlineData(26, 7)]  // Bow
    [InlineData(29, 8)]  // Unaware
    [InlineData(30, 9)]  // Social Waiting
    [InlineData(31, 10)] // Laugh
    [InlineData(33, 11)] // Applaud
    [InlineData(34, 12)] // Dance
    [InlineData(35, 13)] // Sorrow
    [InlineData(62, 14)] // Charm
    [InlineData(66, 15)] // Shyness
    public void Panel_id_maps_to_the_Mobius_wire_id(int panel, int wire)
    {
        Assert.True(InterludeSocialTable.TryMap(new RequestActionUseId(panel), out var id));
        Assert.Equal(wire, id.Value);
    }

    [Fact]
    public void Table_has_exactly_the_fourteen_Mobius_rows_and_no_identity_mapping()
    {
        Assert.Equal(14, InterludeSocialTable.All.Count);
        Assert.DoesNotContain(InterludeSocialTable.All, r => r.Panel == r.Wire.Value);
        Assert.False(InterludeSocialTable.TryMap(new RequestActionUseId(15), out _)); // 15 is LEVEL_UP, not a panel id
    }

    [Fact]
    public async Task Dance_panel_sends_wire_12_to_self_and_peers()
    {
        var (kit, rec) = KitWithBridge();
        var (a, aEntity) = await kit.EnterAsync();
        var (_, bEntity) = await kit.EnterAsync();

        Assert.Null(await kit.World.TryCharacterActionAsync(a, ActionProtocol.SocialDance, 0, default));

        var call = Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutSocialAction)));
        var watchers = Assert.IsAssignableFrom<IReadOnlyList<int>>(call[0]);
        Assert.Contains(aEntity.ObjectId, watchers);
        Assert.Contains(bEntity.ObjectId, watchers);
        Assert.Equal(aEntity.ObjectId, (int)call[1]!);
        Assert.Equal(SocialActionId.Dance, (SocialActionId)call[3]!);
    }

    [Fact]
    public async Task Social_is_refused_during_the_sit_lock_and_never_broadcast()
    {
        var (kit, rec) = KitWithBridge();
        var (a, _) = await kit.EnterAsync();

        Assert.Null(await kit.World.TryCharacterActionAsync(a, ActionProtocol.SitStand, 0, default));
        Assert.Equal(ActionProtocol.Blocked,
            await kit.World.TryCharacterActionAsync(a, ActionProtocol.SocialGreeting, 0, default));
        await kit.FinishSitTransitionAsync();
        Assert.Null(await kit.World.TryCharacterActionAsync(a, ActionProtocol.SitStand, 0, default));
        // Standing up: logical sitting (intention REST) holds until StandUpTask.
        Assert.Equal(ActionProtocol.Blocked,
            await kit.World.TryCharacterActionAsync(a, ActionProtocol.SocialGreeting, 0, default));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutSocialAction)));

        await kit.FinishSitTransitionAsync();
        rec.Calls.Clear();
        Assert.Null(await kit.World.TryCharacterActionAsync(a, ActionProtocol.SocialGreeting, 0, default));
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutSocialAction)));
    }

    [Fact]
    public async Task Sit_locks_the_seat_for_2500_ms()
    {
        var (kit, rec) = KitWithBridge();
        var (a, elf) = await kit.EnterAsync();
        string waits = nameof(IWorldEventPublisher.FanoutChangeWaitType);

        Assert.Null(await kit.World.TryCharacterActionAsync(a, ActionProtocol.SitStand, 0, default));
        Assert.True(elf.Sitting);
        Assert.True(elf.SittingInProgress);

        // Mobius standUp: `if (_sittingInProgress) return;`
        Assert.Equal(ActionProtocol.Blocked, await kit.World.TryCharacterActionAsync(a, ActionProtocol.SitStand, 0, default));
        Assert.Single(rec.Of(waits));

        long due = elf.SitTransitionDueMs;
        kit.AdvanceToTickCovering(due - ZoneSimulationSettings.StepMilliseconds);
        kit.World.StepSimulationWithoutEconomyWait();
        Assert.True(elf.SittingInProgress);

        await kit.FinishSitTransitionAsync();
        Assert.False(elf.SittingInProgress);
        Assert.True(elf.Sitting);
    }

    [Fact]
    public async Task Stand_keeps_logical_sitting_until_StandUpTask_completes()
    {
        var (kit, rec) = KitWithBridge();
        var (a, elf) = await kit.EnterAsync();

        Assert.Null(await kit.World.TryCharacterActionAsync(a, ActionProtocol.SitStand, 0, default));
        await kit.FinishSitTransitionAsync();
        Assert.Null(await kit.World.TryCharacterActionAsync(a, ActionProtocol.SitStand, 0, default));

        var waits = rec.Of(nameof(IWorldEventPublisher.FanoutChangeWaitType));
        Assert.Equal(2, waits.Count);
        Assert.Equal(ActionProtocol.WaitStanding, (int)waits[1][3]!);
        Assert.True(elf.Sitting);
        Assert.True(elf.SittingInProgress);
        Assert.Equal(ActionProtocol.Sitting, await kit.World.TryMoveAsync(a, elf.X + 100, elf.Y, elf.Z, default));

        await kit.FinishSitTransitionAsync();
        Assert.False(elf.Sitting);
        Assert.False(elf.SittingInProgress);
        Assert.Null(await kit.World.TryMoveAsync(a, elf.X + 100, elf.Y, elf.Z, default));
    }
}

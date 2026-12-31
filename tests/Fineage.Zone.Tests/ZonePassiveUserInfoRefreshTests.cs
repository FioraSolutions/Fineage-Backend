using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZonePassiveUserInfoRefreshTests
{
    [Fact]
    public async Task Esprit_only_player_moving_does_not_fan_out_user_info()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        player.KnownSkills[171] = 8;
        rec.Calls.Clear();

        kit.World.SetMoveActive(player, true);
        kit.World.SetMoveActive(player, false);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo)));
    }

    [Fact]
    public async Task Player_without_movement_gated_passive_emits_no_user_info_on_move_toggle()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        rec.Calls.Clear();
        kit.World.SetMoveActive(player, true);
        kit.World.SetMoveActive(player, false);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo)));
    }

    [Fact]
    public async Task Shadow_sense_night_flip_sends_user_info_when_accuracy_changes()
    {
        long refMs = 1_700_000_000_000L;
        var gameTime = new ZoneGameTime(refMs);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(refMs + ZoneGameTime.MillisPerIgDay * 10 / 24);
        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        player.KnownSkills[294] = 1;
        kit.World.StepSimulationWithoutEconomyWait();
        rec.Calls.Clear();
        kit.AdvanceToTickCovering(refMs + ZoneGameTime.MillisPerIgDay * 2 / 24);
        kit.World.StepSimulationWithoutEconomyWait();
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo)));
    }

    [Fact]
    public async Task Night_flip_without_shadow_sense_emits_no_user_info()
    {
        long refMs = 1_700_000_000_000L;
        var gameTime = new ZoneGameTime(refMs);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(refMs + ZoneGameTime.MillisPerIgDay * 10 / 24);
        await kit.EnterAsync(classId: 0, level: 40);
        kit.World.StepSimulationWithoutEconomyWait();
        rec.Calls.Clear();
        kit.AdvanceToTickCovering(refMs + ZoneGameTime.MillisPerIgDay * 2 / 24);
        kit.World.StepSimulationWithoutEconomyWait();
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo)));
    }
}
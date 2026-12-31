using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis ConditionPlayerState.RUNNING (Esprit 171) and ConditionGameTime (Shadow Sense 294).</summary>
public sealed class ZonePassiveRunningNightTests
{
    const int Esprit = 171;
    const int ShadowSense = 294;

    [Fact]
    public async Task Esprit_regHp_bonus_only_while_moving_and_running()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 0, level: 40);
        player.KnownSkills[Esprit] = 8;
        player.Sitting = false;
        player.MoveActive = false;
        player.Running = true;
        double standing = kit.World.RegenRate(player).Hp;

        player.MoveActive = true;
        player.Running = false;
        double walking = kit.World.RegenRate(player).Hp;

        player.Running = true;
        double running = kit.World.RegenRate(player).Hp;

        Assert.True(running > standing, $"running {running} vs standing {standing}");
        Assert.True(walking < standing, $"walking base rate {walking} vs standing {standing}");
        Assert.True(running > walking, $"running {running} vs walking {walking}");
    }

    [Fact]
    public async Task Shadow_sense_accuracy_applies_only_at_night()
    {
        long refMs = 1_700_000_000_000L;
        long nightMs = refMs + ZoneGameTime.MillisPerIgDay * 2 / 24;
        long dayMs = refMs + ZoneGameTime.MillisPerIgDay * 10 / 24;
        var gameTime = new ZoneGameTime(refMs);

        var nightKit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        nightKit.Now = DateTimeOffset.FromUnixTimeMilliseconds(nightMs);
        var (_, nightPlayer) = await nightKit.EnterAsync(classId: 0, level: 40);
        nightPlayer.KnownSkills[ShadowSense] = 1;
        int nightAcc = nightKit.World.PlayerStats(nightPlayer).Accuracy;

        var dayKit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: gameTime);
        dayKit.Now = DateTimeOffset.FromUnixTimeMilliseconds(dayMs);
        var (_, dayPlayer) = await dayKit.EnterAsync(classId: 0, level: 40);
        dayPlayer.KnownSkills[ShadowSense] = 1;
        int dayAcc = dayKit.World.PlayerStats(dayPlayer).Accuracy;

        Assert.True(nightAcc > dayAcc, $"night {nightAcc} vs day {dayAcc}");
        Assert.Equal(3, nightAcc - dayAcc);
    }
}
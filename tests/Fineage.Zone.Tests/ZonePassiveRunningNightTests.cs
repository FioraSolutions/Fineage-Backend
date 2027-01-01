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
        player.CurHp = Math.Max(1, player.MaxHp - 500);
        player.Sitting = false;
        player.MoveActive = false;
        player.Running = false;
        double standingBare = kit.World.RegenRate(player).Hp;

        player.MoveActive = true;
        player.Running = false;
        double walkingBare = kit.World.RegenRate(player).Hp;

        player.Running = true;
        double runningBare = kit.World.RegenRate(player).Hp;

        Assert.True(walkingBare < standingBare, $"aCis walking ×1.0 vs standing ×1.1: {walkingBare} vs {standingBare}");
        Assert.True(runningBare < standingBare, $"aCis running posture ×0.7 vs standing ×1.1: {runningBare} vs {standingBare}");

        player.KnownSkills[Esprit] = 8;
        ZoneWorld.InvalidatePlayerStatModsCache(player);
        double runningWithEsprit = kit.World.RegenRate(player).Hp;
        Assert.True(runningWithEsprit > runningBare,
            $"Esprit regHp add under running gate: {runningWithEsprit} vs bare run {runningBare}");

        player.MoveActive = false;
        player.Running = false;
        ZoneWorld.InvalidatePlayerStatModsCache(player);
        double standingWithSkill = kit.World.RegenRate(player).Hp;
        Assert.Equal(standingBare, standingWithSkill, precision: 3);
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
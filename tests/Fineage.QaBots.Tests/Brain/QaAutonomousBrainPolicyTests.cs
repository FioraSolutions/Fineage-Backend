using Fineage.QaBots.Brain;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Brain;

public sealed class QaAutonomousBrainPolicyTests
{
    static QaAutonomousBrainConfig DefaultConfig(int maxLoopSwitches = 8) =>
        new()
        {
            PreferredHuntingGroundId = "ti_gremlins",
            TargetLevel = 6,
            ShotItemId = 1835,
            MinShotStack = 50,
            BuyCount = 200,
            MerchantNpcTemplateId = 30004,
            BuyListId = 14,
            BuyItemId = 1835,
            MaxInventoryBagSlots = 80,
            MaxDeathsPerGround = 2,
            MaxStateSwitchesWithoutProgress = maxLoopSwitches,
        };

    static QaWorldSnapshot Snap(
        int hp,
        int maxHp,
        int level = 2,
        long exp = 100,
        long adena = 10_000,
        int shotCount = 200,
        IReadOnlyList<QaBagEntry>? bag = null)
    {
        var entries = bag?.ToList() ?? [];
        if (shotCount > 0)
            entries.Add(new QaBagEntry(10, 1835, shotCount, -1, ""));
        entries.Add(new QaBagEntry(11, 57, (int)adena, -1, ""));
        return new QaWorldSnapshot(
            1,
            0,
            0,
            0,
            hp,
            maxHp,
            50,
            50,
            level,
            0,
            exp,
            0,
            false,
            null,
            new QaEquippedSnapshot([], entries.Where(e => e.ItemId != 57).ToList(), adena, level),
            [],
            DateTimeOffset.UtcNow);
    }

    [Fact]
    public void Simulated_sequence_hunt_no_shots_buy_hunt_death_recovery()
    {
        var config = DefaultConfig();
        var state = new QaAutonomousBrainPolicyState { AutoSoulshotEnabled = true, CurrentGroundId = "ti_gremlins" };
        long buyCost = 1_000;

        var sequence = new[]
        {
            Snap(80, 100, exp: 100, shotCount: 200),
            Snap(80, 100, exp: 100, shotCount: 10),
            Snap(80, 100, exp: 120, shotCount: 200),
            Snap(0, 100, exp: 120, shotCount: 200),
            Snap(30, 100, exp: 120, shotCount: 200),
            Snap(95, 100, exp: 120, shotCount: 200),
            Snap(95, 100, exp: 120, shotCount: 200),
        };

        var modes = new List<QaAutonomousBrainMode>();
        foreach (var snap in sequence)
        {
            var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, buyCost, out var terminal);
            QaAutonomousBrainPolicy.RecordDecision(state, decision);
            if (terminal is QaActionResult.Stopped or QaActionResult.ConfigurationError)
                break;
            modes.Add(decision.Mode);

            if (decision.Mode == QaAutonomousBrainMode.Respawn)
                state.DeathRecoveryPhase = QaDeathRecoveryPhase.Recovering;
            else if (decision.Mode == QaAutonomousBrainMode.Recover)
            {
                if (QaAutonomousBrainPolicy.HpFraction(snap) >= config.RestStopHpFraction)
                    state.DeathRecoveryPhase = QaDeathRecoveryPhase.Returning;
            }
            else if (decision.Mode == QaAutonomousBrainMode.ReturnToHunt)
                state.DeathRecoveryPhase = QaDeathRecoveryPhase.None;
            else if (decision.Mode == QaAutonomousBrainMode.BuySoulshots)
                state.LastShotStack = QaAutonomousBrainPolicy.CountItem(snap, config.ShotItemId);
            else if (decision.Mode == QaAutonomousBrainMode.EnsureSoulshots)
                state.AutoSoulshotEnabled = true;
        }

        Assert.Contains(QaAutonomousBrainMode.Hunt, modes);
        Assert.Contains(QaAutonomousBrainMode.BuySoulshots, modes);
        Assert.Contains(QaAutonomousBrainMode.Respawn, modes);
        Assert.Contains(QaAutonomousBrainMode.Recover, modes);
        Assert.Contains(QaAutonomousBrainMode.ReturnToHunt, modes);
        Assert.True(state.ImportantEvents.Count >= 4);
    }

    [Fact]
    public void Broke_level_one_bot_farms_or_pursues_newbie_shots_instead_of_out_of_money()
    {
        var config = DefaultConfig();
        var state = new QaAutonomousBrainPolicyState();
        var snap = Snap(80, 100, level: 1, adena: 0, shotCount: 0);
        snap = snap with { ClassId = 0, Exp = 0 };
        var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, requiredBuyAdena: 1600, out var terminal);
        Assert.Null(terminal);
        Assert.True(
            decision.Mode is QaAutonomousBrainMode.Hunt or QaAutonomousBrainMode.NewbieSoulshotQuest,
            $"mode was {decision.Mode}");
    }

    [Fact]
    public void Broke_bot_with_shots_below_min_hunts_without_stopping_when_newbie_quest_done()
    {
        var config = DefaultConfig();
        var state = new QaAutonomousBrainPolicyState();
        var bag = new List<QaBagEntry>
        {
            new(1, 8542, 12, -1, ""),
            new(2, 57, 0, -1, ""),
        };
        var snap = Snap(80, 100, level: 5, adena: 0, shotCount: 0, bag: bag);
        snap = snap with { ClassId = 0 };
        var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, requiredBuyAdena: 1600, out var terminal);
        Assert.Null(terminal);
        Assert.Equal(QaAutonomousBrainMode.Hunt, decision.Mode);
        Assert.Contains("farm_without_shots", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Full_bag_stops_cleanly()
    {
        var config = DefaultConfig();
        var state = new QaAutonomousBrainPolicyState();
        var bag = Enumerable.Range(0, 80).Select(i => new QaBagEntry(i + 100, 1, 1, -1, "")).ToList();
        var snap = Snap(80, 100, shotCount: 0, bag: bag);
        var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, requiredBuyAdena: 1000, out var terminal);
        Assert.Equal(QaAutonomousBrainMode.StopRun, decision.Mode);
        Assert.IsType<QaActionResult.Stopped>(terminal);
        Assert.Equal("full_bag", ((QaActionResult.Stopped)terminal!).Reason);
    }

    [Fact]
    public void Endless_loop_detection_stops_cleanly()
    {
        var config = DefaultConfig(maxLoopSwitches: 3);
        var state = new QaAutonomousBrainPolicyState { CurrentGroundId = "ti_gremlins" };
        var snap = Snap(80, 100, exp: 50, shotCount: 200);

        QaActionResult? terminal = null;
        for (int i = 0; i < 6; i++)
        {
            state.AutoSoulshotEnabled = i % 2 == 0;
            var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, 1000, out terminal);
            if (terminal is QaActionResult.Stopped)
                break;
            Assert.True(decision.Mode is QaAutonomousBrainMode.Hunt or QaAutonomousBrainMode.EnsureSoulshots);
        }

        Assert.IsType<QaActionResult.Stopped>(terminal);
        Assert.Equal("decision_loop", ((QaActionResult.Stopped)terminal!).Reason);
    }

    [Fact]
    public void Hysteresis_rest_does_not_oscillate_between_30_and_90_percent()
    {
        var config = DefaultConfig();
        var state = new QaAutonomousBrainPolicyState { AutoSoulshotEnabled = true, CurrentGroundId = "ti_gremlins" };
        var hpLevels = new[] { 25, 40, 55, 70, 85, 92 };

        var modes = hpLevels.Select(hp =>
        {
            var snap = Snap(hp, 100, shotCount: 200);
            return QaAutonomousBrainPolicy.Decide(snap, config, state, 1000, out _).Mode;
        }).ToList();

        Assert.Equal(QaAutonomousBrainMode.Rest, modes[0]);
        Assert.All(modes.Skip(1).Take(4), m => Assert.Equal(QaAutonomousBrainMode.Rest, m));
        Assert.Equal(QaAutonomousBrainMode.Hunt, modes[^1]);
        Assert.False(state.IsResting);
    }

    [Fact]
    public void Missing_merchant_is_configuration_error_not_refused()
    {
        var config = new QaAutonomousBrainConfig
        {
            PreferredHuntingGroundId = "ti_gremlins",
            TargetLevel = 6,
            ShotItemId = 1835,
            MinShotStack = 50,
            BuyCount = 200,
            MerchantNpcTemplateId = null,
            BuyListId = 14,
            BuyItemId = 1835,
        };
        var state = new QaAutonomousBrainPolicyState { AutoSoulshotEnabled = true, CurrentGroundId = "ti_gremlins" };
        var bag = new List<QaBagEntry>
        {
            new(1, 1835, 10, -1, ""),
            new(2, 8542, 12, -1, ""),
            new(3, 57, 10_000, -1, ""),
        };
        var snap = Snap(80, 100, level: 5, shotCount: 0, bag: bag);
        _ = QaAutonomousBrainPolicy.Decide(snap, config, state, 0, out var terminal);
        Assert.IsType<QaActionResult.ConfigurationError>(terminal);
        Assert.IsNotType<QaActionResult.Refused>(terminal);
    }

    [Fact]
    public void Same_seed_identical_decisions_when_timing_rng_advances()
    {
        const int seed = 1565;
        const int botId = 0;

        static IReadOnlyList<string> DecisionTrail(int seed, int botId, bool burnTiming)
        {
            var config = new QaAutonomousBrainConfig
            {
                PreferredHuntingGroundId = "ti_gremlins",
                TargetLevel = 6,
                ShotItemId = 1835,
                MinShotStack = 50,
                BuyCount = 200,
                MerchantNpcTemplateId = 30004,
                BuyListId = 14,
                BuyItemId = 1835,
            };
            var timing = QaHumanTiming.CreateTimingRng(seed, botId);
            if (burnTiming)
            {
                for (int i = 0; i < 50; i++)
                    _ = QaHumanTiming.BetweenDecisions(timing);
            }

            var state = new QaAutonomousBrainPolicyState { AutoSoulshotEnabled = true, CurrentGroundId = "ti_gremlins" };
            var trail = new List<string>();
            foreach (int hp in new[] { 80, 25, 60, 95 })
            {
                var snap = Snap(hp, 100, shotCount: 200);
                var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, 5000, out _);
                trail.Add($"{decision.Mode}:{decision.Reason}");
                if (decision.Mode == QaAutonomousBrainMode.Rest)
                    state.IsResting = true;
                if (hp >= 95)
                    state.IsResting = false;
            }

            return trail;
        }

        IReadOnlyList<string> a = DecisionTrail(seed, botId, burnTiming: false);
        IReadOnlyList<string> b = DecisionTrail(seed, botId, burnTiming: true);
        Assert.Equal(a, b);
        Assert.NotEqual(
            QaHumanTiming.CreateTimingRng(seed, botId).Next(),
            QaAutonomousBrainPolicy.CreatePolicyRng(seed, botId).Next());
    }

    [Fact]
    public void Priority_order_dead_before_rest_before_shots()
    {
        var config = DefaultConfig();
        var state = new QaAutonomousBrainPolicyState
        {
            IsResting = true,
            AutoSoulshotEnabled = false,
            CurrentGroundId = "ti_gremlins",
        };
        var dead = Snap(0, 100, shotCount: 0);
        var decision = QaAutonomousBrainPolicy.Decide(dead, config, state, 1000, out _);
        Assert.Equal(QaAutonomousBrainMode.Respawn, decision.Mode);
    }
}
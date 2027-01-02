using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Director;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Panel;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

/// <summary>Claude conditional self-merge requirements for PR #1726.</summary>
public sealed class QaDirectorConditionalMergeTests
{
    const string GroundA = "ti_gremlins";
    const string GroundB = "ti_einhovant_outskirts";

    static readonly FakeTime Time = new();

    [Fact]
    public void Decide_uses_llm_hunting_ground_B_when_bot_was_on_A()
    {
        var state = new QaAutonomousBrainPolicyState { CurrentGroundId = GroundA, AutoSoulshotEnabled = true };
        var snap = Snap(level: 1);
        var perception = Perception(level: 1, grounds: [GroundA, GroundB]);
        var goal = new QaDirectorGoal(QaDirectorGoalKind.HuntGround, HuntingGroundId: GroundB);
        QaDirectorGoalApplicator.Apply(state, goal, perception, Time.Now);

        var config = Config(preferredGround: GroundA);
        QaAutonomousBrainDecision decision = QaAutonomousBrainPolicy.Decide(snap, config, state, 0, out _);
        Assert.Equal(QaAutonomousBrainMode.Hunt, decision.Mode);
        Assert.Equal($"grind_{GroundB}", decision.Reason);
    }

    [Fact]
    public void Decide_returns_to_normal_policy_after_goal_ttl_expires()
    {
        var state = new QaAutonomousBrainPolicyState { CurrentGroundId = GroundA };
        var snap = Snap(level: 1);
        var perception = Perception(level: 1, grounds: [GroundA, GroundB]);
        QaDirectorGoalApplicator.Apply(
            state,
            new QaDirectorGoal(QaDirectorGoalKind.HuntGround, HuntingGroundId: GroundB),
            perception,
            Time.Now);

        Time.Advance(QaDirectorService.ActiveGoalTtl + TimeSpan.FromSeconds(1));
        QaDirectorGoalApplicator.ExpireActiveGoalIfNeeded(state, snap, Config(GroundA), EnabledSettings(), Time.Now);

        Assert.Null(state.DirectorPreferredHuntingGroundId);
        Assert.Null(state.CurrentGroundId);
        state.AutoSoulshotEnabled = true;
        QaAutonomousBrainDecision decision = QaAutonomousBrainPolicy.Decide(
            snap,
            Config(GroundA),
            state,
            0,
            out _);
        Assert.Equal($"grind_{GroundA}", decision.Reason);
    }

    [Fact]
    public void Stall_trigger_then_new_llm_goal_stays_active_after_ten_expire_ticks()
    {
        var snap = Snap(level: 1);
        var perception = Perception(level: 1, grounds: [GroundA, GroundB]);
        var state = new QaAutonomousBrainPolicyState { DirectorSliceStallSignal = true };
        QaDirectorGoalApplicator.Apply(
            state,
            new QaDirectorGoal(QaDirectorGoalKind.HuntGround, HuntingGroundId: GroundA),
            perception,
            Time.Now);
        Assert.Equal(GroundA, state.DirectorPreferredHuntingGroundId);

        QaDirectorTriggerPolicy.ConsumeTriggerSideEffects(
            state,
            QaDirectorTrigger.StuckSliceStall,
            snap,
            perception,
            Time.Now);
        Assert.Null(state.DirectorPreferredHuntingGroundId);

        QaDirectorGoalApplicator.Apply(
            state,
            new QaDirectorGoal(QaDirectorGoalKind.HuntGround, HuntingGroundId: GroundB),
            perception,
            Time.Now.AddSeconds(1));

        for (int i = 0; i < 10; i++)
            QaDirectorGoalApplicator.ExpireActiveGoalIfNeeded(
                state,
                snap,
                Config(GroundA),
                EnabledSettings(),
                Time.Now.AddSeconds(2 + i));

        Assert.Equal(GroundB, state.DirectorPreferredHuntingGroundId);
        Assert.Equal(GroundB, state.CurrentGroundId);
    }

    [Fact]
    public void Disabled_panel_mode_clears_active_and_pending_goals_on_next_expire_tick()
    {
        string secretsPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secretsPath, """{"directorApiKeys":{"127.0.0.1":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}}""");
            var store = new QaPanelSecretsStore(secretsPath);
            using var runtime = new QaPanelDirectorRuntime(store);
            runtime.UpdateSettings(new QaPanelDirectorSettings
            {
                PanelMode = QaPanelDirectorPanelMode.Active,
                ProviderBaseUrl = "http://127.0.0.1:9/v1",
                MaxCallsPerHour = 10,
                MaxCallsPerDay = 50,
            });
            var host = (QaDirectorDeferredHost)runtime.CreateHost();
            var state = new QaAutonomousBrainPolicyState
            {
                DirectorPreferredHuntingGroundId = GroundA,
                DirectorLastGoal = new QaDirectorGoal(QaDirectorGoalKind.HuntGround, HuntingGroundId: GroundA),
                CurrentGroundId = GroundA,
                DirectorPendingGoal = new QaDirectorGoal(QaDirectorGoalKind.HuntGround, HuntingGroundId: GroundB),
            };
            var snap = Snap(1);
            var perception = Perception(1, grounds: [GroundA, GroundB]);

            runtime.UpdateSettings(new QaPanelDirectorSettings
            {
                PanelMode = QaPanelDirectorPanelMode.Disabled,
                ProviderBaseUrl = "http://127.0.0.1:9/v1",
                MaxCallsPerHour = 10,
                MaxCallsPerDay = 50,
            });

            host.ExpireGoalsIfNeeded(snap, Config(GroundA), state);
            Assert.Null(state.DirectorPreferredHuntingGroundId);
            Assert.Null(state.DirectorLastGoal);
            Assert.Null(state.DirectorPendingGoal);
            Assert.Null(state.CurrentGroundId);
        }
        finally
        {
            File.Delete(secretsPath);
        }
    }

    [Fact]
    public async Task Director_key_for_host_A_and_url_host_B_sends_zero_http_calls()
    {
        string secretsPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secretsPath, "{}");
            var store = new QaPanelSecretsStore(secretsPath);
            store.WriteDirectorApiKey("https://openrouter.ai/api/v1", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
            using var runtime = new QaPanelDirectorRuntime(store);
            runtime.UpdateSettings(new QaPanelDirectorSettings
            {
                PanelMode = QaPanelDirectorPanelMode.Active,
                ProviderBaseUrl = "http://127.0.0.1:9/v1",
                MaxCallsPerHour = 10,
                MaxCallsPerDay = 50,
            });
            var host = (QaDirectorDeferredHost)runtime.CreateHost();
            int callsBefore = runtime.Settings.HttpCallsInWindow;
            var state = new QaAutonomousBrainPolicyState
            {
                DirectorBaselineRecorded = true,
                DirectorLevelUpLatch = true,
                DirectorObservedLevel = 1,
            };
            var snap = Snap(2);
            var perception = Perception(2, grounds: [GroundA, GroundB]);
            QaDirectorTriggerPolicy.SyncObservedState(snap, Config(GroundA), state, perception, Time.Now);
            Time.Advance(TimeSpan.FromSeconds(20));

            await host.TryRequestGoalAsync(
                TestCtx(),
                snap,
                perception,
                Config(GroundA),
                state,
                CancellationToken.None);
            for (int i = 0; i < 50; i++)
            {
                if (!host.IsCallInFlight(0))
                    break;
                await Task.Delay(20);
            }

            Assert.Equal(callsBefore, runtime.Settings.HttpCallsInWindow);
        }
        finally
        {
            File.Delete(secretsPath);
        }
    }

    [Fact]
    public void Active_mode_invalid_provider_url_rejected_and_preserves_prior_settings()
    {
        string secretsPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secretsPath, "{}");
            var store = new QaPanelSecretsStore(secretsPath);
            using var runtime = new QaPanelDirectorRuntime(store);
            const string validUrl = "http://127.0.0.1:9/v1";
            runtime.UpdateSettings(new QaPanelDirectorSettings
            {
                PanelMode = QaPanelDirectorPanelMode.Offline,
                ProviderBaseUrl = validUrl,
                MaxCallsPerHour = 10,
                MaxCallsPerDay = 50,
            });

            var ex = Assert.ThrowsAny<Exception>(() => runtime.UpdateSettings(new QaPanelDirectorSettings
            {
                PanelMode = QaPanelDirectorPanelMode.Active,
                ProviderBaseUrl = "not-a-valid-url",
                MaxCallsPerHour = 10,
                MaxCallsPerDay = 50,
            }));
            Assert.NotNull(ex.Message);

            Assert.Equal(QaPanelDirectorPanelMode.Offline, runtime.Settings.PanelMode);
            Assert.Equal(validUrl, runtime.Settings.ProviderBaseUrl);

            var host = (QaDirectorDeferredHost)runtime.CreateHost();
            var state = new QaAutonomousBrainPolicyState();
            host.ExpireGoalsIfNeeded(Snap(1), Config(GroundA), state);
        }
        finally
        {
            File.Delete(secretsPath);
        }
    }

    [Fact]
    public void Merchant_goal_rejected_when_shots_already_sufficient()
    {
        var perception = Perception(shots: 200, grounds: [GroundA]);
        var ctx = QaDirectorGoalValidator.BuildContext(perception, Config(GroundA), Snap(1));
        bool ok = QaDirectorGoalValidator.TryParseAndValidate(
            """{"kind":"Merchant","npcTemplateId":30001}""",
            ctx,
            perception,
            out _,
            out string? err);
        Assert.False(ok);
        Assert.Contains("shots already sufficient", err!, StringComparison.OrdinalIgnoreCase);
    }

    static QaAutonomousBrainConfig Config(string? preferredGround = null) =>
        new()
        {
            PreferredHuntingGroundId = preferredGround ?? GroundA,
            TargetLevel = 6,
            MinShotStack = 50,
            ShotItemId = 1835,
        };

    static QaDirectorRuntimeSettings EnabledSettings() =>
        new(true, 30, 0, 200, 0);

    static QaWorldSnapshot Snap(int level)
    {
        QaWorldSnapshot baseSnap = QaDirectorTestFixtures.TiSnap(level);
        var inventory = new QaEquippedSnapshot(
            [],
            [new QaBagEntry(1, NewbieShotQuestOracle.NoviceSoulshotItemId, 200, 0, "")],
            1_000_000,
            level);
        return baseSnap with { Inventory = inventory };
    }

    static BotPerceptionSnapshot Perception(int level = 1, int shots = 100, string[]? grounds = null) =>
        new()
        {
            Id = "t",
            Why = "t",
            Self = new PerceptionSelf(level, 0, 100, 100, "stand", "none", 0, 10, 10, shots),
            Place = new PerceptionPlace("Talking Island", "area", "outdoor", null),
            Npcs = [],
            Mobs = [],
            Loot = new PerceptionLoot(0, -1),
            Quests = [],
            Grounds = (grounds ?? [GroundA]).Select(g => new PerceptionGround(g, level, 100, 0)).ToList(),
            Places = ["Talking Island"],
            Plan = "hunt",
            Last10Min = new PerceptionLast10Min(0, 0, 0, 0),
            Failures = [],
        };

    static QaBehaviorContext TestCtx()
    {
        var scenario = new Fineage.QaBots.Scenarios.QaScenario { Seed = 1 };
        var load = new LoadTest.Models.LoadScenario { Name = "t", BotCount = 1 };
        var bot = new LoadTest.Bot.FineageBotClient(load, 0, new LoadTest.Bot.BotStats { BotId = 0 }, new LoadTest.Bot.BotPeerDirectory());
        return new QaBehaviorContext(scenario, bot, new QaActionChannel(bot, new QaTraceRingBuffer()), new Random(1), new QaInventoryLedger())
        {
            RunId = "t",
        };
    }

    sealed class FakeTime : TimeProvider
    {
        DateTimeOffset _now = DateTimeOffset.UtcNow;
        public DateTimeOffset Now => _now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }
}
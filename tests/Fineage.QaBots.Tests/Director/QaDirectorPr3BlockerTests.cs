using System.Reflection;
using System.Text.Json;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Director;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Panel;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorPr3BlockerTests
{
    static readonly FakeTime Time = new();

    [Fact]
    public async Task Initial_snapshot_records_baseline_without_llm_call()
    {
        var budget = new CountingBudget();
        var director = new StubDirector("""{"kind":"HuntGround","huntingGroundId":"ti_gremlins"}""");
        var service = new QaDirectorService(() => director, budget, () => EnabledSettings(), Time);
        var state = new QaAutonomousBrainPolicyState();
        var snap = Snap(level: 5);
        var perception = Perception(level: 5, region: "Talking Island", grounds: ["ti_gremlins"]);

        Assert.False(service.ShouldScheduleCall(snap, Config(), state, perception, out _, out _));
        Assert.Equal(0, budget.Began);
        await RunDeferredOnce(service, state, snap, perception);
        Assert.Equal(0, budget.Began);
    }

    [Fact]
    public async Task Level_up_emits_exactly_one_llm_call()
    {
        var budget = new CountingBudget();
        var director = new StubDirector("""{"kind":"HuntGround","huntingGroundId":"ti_gremlins"}""");
        var service = new QaDirectorService(() => director, budget, () => EnabledSettings(), Time);
        var host = new QaDirectorDeferredHost(() => service);
        var state = new QaAutonomousBrainPolicyState();
        var perception = Perception(level: 4, region: "Talking Island", grounds: ["ti_gremlins"]);
        _ = service.ShouldScheduleCall(Snap(4), Config(), state, perception, out _, out _);

        Time.Advance(TimeSpan.FromSeconds(20));
        var snap6 = Snap(5);
        var perception6 = Perception(level: 5, region: "Talking Island", grounds: ["ti_gremlins"]);
        Assert.True(service.ShouldScheduleCall(snap6, Config(), state, perception6, out var trigger, out _));
        Assert.Equal(QaDirectorTrigger.LevelUp, trigger);

        await host.TryRequestGoalAsync(Ctx(), snap6, perception6, Config(), state, CancellationToken.None);
        for (int i = 0; i < 100; i++)
        {
            if (!host.IsCallInFlight(0))
                break;
            await Task.Delay(20);
        }

        Assert.Equal(1, budget.Began);
        Assert.Equal(1, budget.HttpAcknowledged);
    }

    [Fact]
    public void Out_of_shots_fires_once_on_transition_not_every_cooldown()
    {
        var state = new QaAutonomousBrainPolicyState();
        var config = Config();
        var snap = Snap(1);
        var ok = Perception(shots: 50);
        QaDirectorTriggerPolicy.SyncObservedState(snap, config, state, ok, DateTimeOffset.UtcNow);
        Assert.False(QaDirectorTriggerPolicy.TryBuildTrigger(snap, config, state, ok, DateTimeOffset.UtcNow, out _, out _));

        var empty = Perception(shots: 0);
        var t0 = DateTimeOffset.UtcNow.AddSeconds(20);
        QaDirectorTriggerPolicy.SyncObservedState(snap, config, state, empty, t0);
        Assert.True(QaDirectorTriggerPolicy.TryBuildTrigger(snap, config, state, empty, t0, out var t1, out _));
        Assert.Equal(QaDirectorTrigger.OutOfShots, t1);
        QaDirectorTriggerPolicy.ConsumeTriggerSideEffects(state, t1, snap, ok, t0);
        state.DirectorLastCallUtc = t0;

        var t1b = t0.AddSeconds(20);
        Assert.False(QaDirectorTriggerPolicy.TryBuildTrigger(snap, config, state, empty, t1b, out _, out _));
    }

    [Fact]
    public async Task Rejected_goal_after_http_still_counts_as_call()
    {
        var budget = new CountingBudget();
        var director = new StubDirector("""{"kind":"HuntGround","huntingGroundId":"ti_gremlins"}""");
        var service = new QaDirectorService(() => director, budget, () => EnabledSettings(), Time);
        var state = new QaAutonomousBrainPolicyState { DirectorBaselineRecorded = true };
        Prime(state);
        var snap = Snap(6);
        var perception = Perception(level: 6, region: "Elven Village", grounds: ["elven_starting"]);
        state.DirectorOutOfShotsLatch = true;
        state.DirectorObservedShotsAboveMin = true;
        Time.Advance(TimeSpan.FromSeconds(30));
        Assert.True(service.ShouldScheduleCall(snap, Config(), state, perception, out var trigger, out _));
        await service.ExecuteCallAsync(Ctx(), snap, perception, Config(), state, trigger, "", CancellationToken.None);
        Assert.Equal(1, budget.HttpAcknowledged);
    }

    [Fact]
    public void Hourly_cap_blocks_daily_increment()
    {
        var hourly = new QaPanelHourlyBudget();
        var daily = new QaPanelDailyBudget();
        var budget = new QaPanelDirectorBudget(hourly, daily);
        for (int i = 0; i < 2; i++)
        {
            Assert.True(budget.TryBeginCall(2, 0, 10, 0, 100, out _));
            budget.CompleteSuccessfulCall(10, 10);
        }

        int dailyBeforeBlocked = daily.CallsInWindow;
        Assert.False(budget.TryBeginCall(2, 0, 10, 0, 100, out _));
        Assert.Equal(dailyBeforeBlocked, daily.CallsInWindow);
        Assert.Equal(2, daily.CallsInWindow);
    }

    [Fact]
    public async Task Invalid_json_sets_cooldown_without_budget_burn()
    {
        var budget = new CountingBudget();
        var director = new StubDirector("{not-json", throws: false);
        var service = new QaDirectorService(() => director, budget, () => EnabledSettings(), Time);
        var state = new QaAutonomousBrainPolicyState { DirectorBaselineRecorded = true };
        Prime(state);
        state.DirectorOutOfShotsLatch = true;
        state.DirectorObservedShotsAboveMin = true;
        Time.Advance(TimeSpan.FromSeconds(20));

        var snap = Snap(5);
        var perception = Perception(level: 5, region: "Talking Island", grounds: ["ti_gremlins"]);
        Assert.True(service.ShouldScheduleCall(snap, Config(), state, perception, out var trigger, out _));
        await service.ExecuteCallAsync(Ctx(), snap, perception, Config(), state, trigger, "", CancellationToken.None);

        Assert.Equal(1, budget.Began);
        Assert.Equal(1, budget.HttpAcknowledged);
        Assert.True(state.DirectorLastCallUtc != default);

        Time.Advance(TimeSpan.FromSeconds(5));
        Assert.False(service.ShouldScheduleCall(snap, Config(), state, perception, out _, out _));
        Assert.Equal(1, budget.Began);
    }

    [Fact]
    public async Task Slow_llm_does_not_block_motor_tick()
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var director = new DelayedDirector(tcs.Task);
        var service = new QaDirectorService(() => director, new CountingBudget(), () => EnabledSettings(), Time);
        var host = new QaDirectorDeferredHost(() => service);
        var state = new QaAutonomousBrainPolicyState { DirectorBaselineRecorded = true };
        Prime(state);
        state.DirectorObservedShotsAboveMin = false;
        state.DirectorOutOfShotsLatch = true;
        Time.Advance(TimeSpan.FromMinutes(1));

        var snap = Snap(1);
        var perception = Perception(shots: 0, grounds: ["ti_gremlins"]);
        var started = DateTimeOffset.UtcNow;
        await host.TryRequestGoalAsync(Ctx(), snap, perception, Config(), state, CancellationToken.None);
        var elapsed = DateTimeOffset.UtcNow - started;
        Assert.True(elapsed < TimeSpan.FromSeconds(1));
        Assert.True(host.IsCallInFlight(0));

        tcs.SetResult("""{"kind":"HuntGround","huntingGroundId":"ti_gremlins"}""");
        for (int i = 0; i < 100; i++)
        {
            if (!host.IsCallInFlight(0))
                break;
            await Task.Delay(20);
        }

        Assert.NotNull(state.DirectorPendingGoal);
        Assert.True(host.TryTakePendingGoal(snap, perception, Config(), state, out var applied));
        Assert.NotNull(applied);
        QaDirectorGoalApplicator.Apply(state, applied!, perception, Time.Now);
        Assert.Equal("ti_gremlins", state.DirectorPreferredHuntingGroundId);
    }

    [Fact]
    public async Task Disabled_mode_zero_calls_and_budget_unchanged()
    {
        var budget = new CountingBudget();
        var service = new QaDirectorService(
            () => new StubDirector("{}"),
            budget,
            () => new QaDirectorRuntimeSettings(false, 30, 0, 200, 0),
            Time);
        var state = new QaAutonomousBrainPolicyState { DirectorBaselineRecorded = true, DirectorOutOfShotsLatch = true };
        Prime(state);
        Time.Advance(TimeSpan.FromMinutes(1));
        var snap = Snap(1);
        var perception = Perception(shots: 0);
        Assert.False(service.ShouldScheduleCall(snap, Config(), state, perception, out _, out _));
        await RunDeferredOnce(service, state, snap, perception);
        Assert.Equal(0, budget.Began);
    }

    [Fact]
    public void Settings_hot_reload_uses_new_http_client()
    {
        var secretsPath = Path.GetTempFileName();
        var store = new QaPanelSecretsStore(secretsPath);
        File.WriteAllText(secretsPath, """{"directorApiKeys":{"127.0.0.1":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}}""");
        using var runtime = new QaPanelDirectorRuntime(store);
        runtime.UpdateSettings(new QaPanelDirectorSettings
        {
            PanelMode = QaPanelDirectorPanelMode.Active,
            ProviderBaseUrl = "http://127.0.0.1:9/v1",
            MaxCallsPerHour = 10,
            MaxCallsPerDay = 50,
        });
        var host = runtime.CreateHost();
        object? before = ReadActiveDirector(runtime);

        store.WriteDirectorApiKey("http://127.0.0.1:9/v1", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        runtime.NotifySecretsChanged();
        runtime.UpdateSettings(new QaPanelDirectorSettings
        {
            PanelMode = QaPanelDirectorPanelMode.Active,
            ProviderBaseUrl = "http://127.0.0.1:9/v1",
            MaxCallsPerHour = 10,
            MaxCallsPerDay = 50,
        });
        object? after = ReadActiveDirector(runtime);
        Assert.NotSame(before, after);
        Assert.NotNull(runtime.CreateHost());
        _ = host;
    }

    [Fact]
    public void Wrong_region_ground_rejected_preserves_prior_goal()
    {
        var state = new QaAutonomousBrainPolicyState();
        state.DirectorPreferredHuntingGroundId = "ti_gremlins";
        var perception = Perception(level: 7, region: "Talking Island", grounds: ["ti_gremlins"]);
        string json = """{"kind":"HuntGround","huntingGroundId":"elven_starting"}""";
        var ctx = QaDirectorGoalValidator.BuildContext(perception, Config(), Snap(7));
        bool ok = QaDirectorGoalValidator.TryParseAndValidate(json, ctx, perception, out _, out string? err);
        Assert.False(ok);
        Assert.Contains("not in reachable", err!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ti_gremlins", state.DirectorPreferredHuntingGroundId);
    }

    [Fact]
    public void Goal_expires_after_fifteen_minutes()
    {
        var state = new QaAutonomousBrainPolicyState();
        state.DirectorPreferredHuntingGroundId = "ti_gremlins";
        state.DirectorActiveGoalExpiresUtc = Time.Now + QaDirectorService.ActiveGoalTtl;
        Time.Advance(QaDirectorService.ActiveGoalTtl + TimeSpan.FromSeconds(1));
        QaDirectorGoalApplicator.ExpireActiveGoalIfNeeded(state, Snap(1), Config(), EnabledSettings(), Time.Now);
        Assert.Null(state.DirectorPreferredHuntingGroundId);
        Assert.Null(QaDirectorGoalApplicator.ResolvePreferredGroundId(state, scenarioDefault: null));
    }

    [Fact]
    public async Task Single_bot_restart_blocked_during_emergency_stop()
    {
        string secretsPath = Path.GetTempFileName();
        File.WriteAllText(secretsPath, "{}");
        var config = QaDirectorTestFixtures.LoadMinimalOrchestratorConfig(secretsPath);
        var secrets = new QaPanelSecretsStore(secretsPath);

        var feed = new QaPanelEventFeed();
        using var sup = new QaPanelSupervisorRuntime(secrets, new QaPanelHourlyBudget());
        using var dir = new QaPanelDirectorRuntime(secrets);
        await using var orch = new QaBotOrchestrator(config, sup, dir, feed);
        await orch.EngageEmergencyStopAsync();
        Assert.False((await orch.TryRestartBotAsync(0)).Ok);
        orch.ResetEmergencyStop();
        Assert.True((await orch.TryRestartBotAsync(0)).Ok);
    }

    [Fact]
    public async Task Single_bot_start_blocked_during_emergency_stop()
    {
        string secretsPath = Path.GetTempFileName();
        File.WriteAllText(secretsPath, "{}");
        var config = QaDirectorTestFixtures.LoadMinimalOrchestratorConfig(secretsPath);
        var secrets = new QaPanelSecretsStore(secretsPath);

        var feed = new QaPanelEventFeed();
        using var sup = new QaPanelSupervisorRuntime(secrets, new QaPanelHourlyBudget());
        using var dir = new QaPanelDirectorRuntime(secrets);
        await using var orch = new QaBotOrchestrator(config, sup, dir, feed);
        await orch.EngageEmergencyStopAsync();
        orch.TryStartBot(0, out _);
        Assert.Equal(QaBotWorkerStatus.Stopped, orch.Workers[0].Snapshot.Status);
        orch.ResetEmergencyStop();
        Assert.True(orch.TryStartBot(0, out _));
        Assert.Equal(QaBotWorkerStatus.Running, orch.Workers[0].Snapshot.Status);
        await orch.StopAllAsync();
    }

    [Fact]
    public async Task Emergency_stop_reset_allows_start_all()
    {
        string secretsPath = Path.GetTempFileName();
        File.WriteAllText(secretsPath, "{}");
        var config = QaDirectorTestFixtures.LoadMinimalOrchestratorConfig(secretsPath);
        var secrets = new QaPanelSecretsStore(secretsPath);

        var feed = new QaPanelEventFeed();
        using var sup = new QaPanelSupervisorRuntime(secrets, new QaPanelHourlyBudget());
        using var dir = new QaPanelDirectorRuntime(secrets);
        await using var orch = new QaBotOrchestrator(config, sup, dir, feed);
        await orch.EngageEmergencyStopAsync();
        Assert.True(orch.EmergencyStopEngaged);
        orch.ResetEmergencyStop();
        Assert.False(orch.EmergencyStopEngaged);
        orch.StartAll();
        Assert.Equal(QaBotWorkerStatus.Running, orch.Workers[0].Snapshot.Status);
        await orch.StopAllAsync();
    }

    static async Task RunDeferredOnce(
        QaDirectorService service,
        QaAutonomousBrainPolicyState state,
        QaWorldSnapshot snap,
        BotPerceptionSnapshot perception)
    {
        var host = new QaDirectorDeferredHost(() => service);
        if (service.ShouldScheduleCall(snap, Config(), state, perception, out var trigger, out var detail))
            await service.ExecuteCallAsync(Ctx(), snap, perception, Config(), state, trigger, detail, CancellationToken.None);
        else
            await host.TryRequestGoalAsync(Ctx(), snap, perception, Config(), state, CancellationToken.None);
    }

    static void Prime(QaAutonomousBrainPolicyState state)
    {
        var snap = Snap(5);
        var perception = Perception(level: 5, region: "Talking Island", grounds: ["ti_gremlins"]);
        QaDirectorTriggerPolicy.SyncObservedState(snap, Config(), state, perception, Time.Now);
    }

    static QaBehaviorContext Ctx()
    {
        var scenario = new Scenarios.QaScenario { Seed = 1 };
        var load = new LoadTest.Models.LoadScenario { Name = "t", BotCount = 1 };
        var bot = new LoadTest.Bot.FineageBotClient(load, 0, new LoadTest.Bot.BotStats { BotId = 0 }, new LoadTest.Bot.BotPeerDirectory());
        return new QaBehaviorContext(scenario, bot, new QaActionChannel(bot, new QaTraceRingBuffer()), new Random(1), new QaInventoryLedger())
        {
            RunId = "t",
        };
    }

    static QaAutonomousBrainConfig Config() => new() { MinShotStack = 5, ShotItemId = 1835, BuyListId = 1, BuyItemId = 1835 };

    static QaDirectorRuntimeSettings EnabledSettings() =>
        new(true, 30, 0, 200, 0);

    static QaWorldSnapshot Snap(int level) =>
        new(1, -71338, 258271, -3104, 80, 100, 40, 50, level, 0, 0, 0, false, null, new QaEquippedSnapshot([], [], 0, level), [], Time.Now);

    static BotPerceptionSnapshot Perception(int level = 1, int shots = 100, string region = "Talking Island", string[]? grounds = null) =>
        new()
        {
            Id = "t",
            Why = "t",
            Self = new PerceptionSelf(level, 0, 100, 100, "stand", "none", 0, 10, 10, shots),
            Place = new PerceptionPlace(region, "area", "outdoor", null),
            Npcs = [],
            Mobs = [],
            Loot = new PerceptionLoot(0, -1),
            Quests = [],
            Grounds = (grounds ?? []).Select(g => new PerceptionGround(g, level, 100, 0)).ToList(),
            Places = [region],
            Plan = "hunt",
            Last10Min = new PerceptionLast10Min(0, 0, 0, 0),
            Failures = [],
        };

    sealed class CountingBudget : IQaDirectorBudget
    {
        public int Began { get; private set; }
        public int Completed { get; private set; }

        public bool TryBeginCall(int maxCallsPerHour, long maxTokensPerHour, int maxCallsPerDay, long maxTokensPerDay, int estimatedTokens, out string? reason)
        {
            Began++;
            reason = null;
            return true;
        }

        public int HttpAcknowledged { get; private set; }

        public void CompleteSuccessfulCall(int promptTokens, int completionTokens) => Completed++;

        public void AddTokenUsage(int promptTokens, int completionTokens) { }

        public void AbortCall() { }

        public void AcknowledgeHttpCall() => HttpAcknowledged++;
    }

    sealed class StubDirector(string payload, bool throws = false) : IQaLlmDirector
    {
        public ValueTask<string?> RequestGoalJsonAsync(string compactUserJson, CancellationToken ct) =>
            throws
                ? throw new InvalidOperationException("boom")
                : ValueTask.FromResult<string?>(payload);
    }

    sealed class DelayedDirector(Task<string> payload) : IQaLlmDirector
    {
        public async ValueTask<string?> RequestGoalJsonAsync(string compactUserJson, CancellationToken ct) =>
            await payload.ConfigureAwait(false);
    }

    sealed class FakeTime : TimeProvider
    {
        DateTimeOffset _now = DateTimeOffset.UtcNow;
        public DateTimeOffset Now => _now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    static object? ReadActiveDirector(QaPanelDirectorRuntime runtime)
    {
        FieldInfo? field = typeof(QaPanelDirectorRuntime).GetField("_activeDirector", BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(runtime);
    }
}
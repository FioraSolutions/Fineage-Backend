using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Director;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Panel;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorSimulatedHourIntegrationTests
{
    [Fact]
    public async Task Simulated_hour_phases_match_exact_call_budget_and_ground_overlay()
    {
        var time = new FakeTimeProvider();
        int httpCalls = 0;
        var director = new CountingDirector(() => Interlocked.Increment(ref httpCalls));
        var budget = new UnlimitedBudget();
        bool enabled = true;
        var service = new QaDirectorService(
            () => director,
            budget,
            () => new QaDirectorRuntimeSettings(enabled, 30, 0, 200, 0),
            time);
        var host = new QaDirectorDeferredHost(() => service);
        var state = new QaAutonomousBrainPolicyState();
        var config = Config();
        var ctx = Ctx();

        async Task TickAsync(QaWorldSnapshot snap, BotPerceptionSnapshot perception)
        {
            await host.TryRequestGoalAsync(ctx, snap, perception, config, state, CancellationToken.None);
            for (int i = 0; i < 80; i++)
            {
                if (!host.IsCallInFlight(0))
                    break;
                await Task.Delay(5);
            }

            if (host.TryTakePendingGoal(snap, perception, config, state, out QaDirectorGoal? goal) && goal is not null)
                QaDirectorGoalApplicator.Apply(state, goal, perception, time.GetUtcNow());
        }

        QaWorldSnapshot snap = TiSnap(1);
        var perception = Perception(shots: 50);
        _ = service.ShouldScheduleCall(snap, config, state, perception, out _, out _);
        Assert.Equal(0, httpCalls);

        perception = Perception(shots: 0);
        await TickAsync(snap, perception);
        Assert.Equal(1, httpCalls);
        Assert.Equal("ti_gremlins", state.DirectorPreferredHuntingGroundId);

        time.Advance(TimeSpan.FromSeconds(5));
        snap = TiSnap(2);
        perception = Perception(level: 2, shots: 0);
        Assert.False(service.ShouldScheduleCall(snap, config, state, perception, out _, out _));
        Assert.True(state.DirectorLevelUpLatch);

        time.Advance(TimeSpan.FromSeconds(12));
        snap = TiSnap(2);
        perception = Perception(level: 2, shots: 0);
        await TickAsync(snap, perception);
        Assert.Equal(2, httpCalls);
        Assert.False(state.DirectorLevelUpLatch);

        snap = SnapWithHp(TiSnap(2), curHp: 0, maxHp: 100);
        perception = Perception(level: 2, shots: 0);
        QaDirectorTriggerPolicy.SyncObservedState(snap, config, state, perception, time.GetUtcNow());
        Assert.True(state.DirectorDeathLatch);

        time.Advance(TimeSpan.FromSeconds(16));
        snap = SnapWithHp(TiSnap(2), curHp: 100, maxHp: 100);
        perception = Perception(level: 2, shots: 0);
        await TickAsync(snap, perception);
        Assert.Equal(3, httpCalls);
        Assert.Equal("ti_gremlins", state.DirectorPreferredHuntingGroundId);

        enabled = false;
        DateTimeOffset hourEnd = time.GetUtcNow() + TimeSpan.FromHours(1);
        while (time.GetUtcNow() < hourEnd)
        {
            time.Advance(TimeSpan.FromMinutes(2));
            snap = TiSnap(2);
            perception = Perception(level: 2, shots: 0);
            state.DirectorOutOfShotsLatch = true;
            await TickAsync(snap, perception);
        }

        Assert.Equal(3, httpCalls);
        Assert.Null(state.DirectorPreferredHuntingGroundId);
        Assert.Equal("ti_gremlins", HuntingGroundSelector.SelectForLevel(2, null).Id);
    }

    [Fact]
    public async Task Simulated_hour_respects_hourly_cap_with_real_trigger_loop()
    {
        const int maxCallsPerHour = 4;
        var time = new FakeTimeProvider();
        int httpCalls = 0;
        var director = new CountingDirector(() => Interlocked.Increment(ref httpCalls));
        var budget = new QaPanelDirectorBudget(new QaPanelHourlyBudget(), new QaPanelDailyBudget());
        var service = new QaDirectorService(() => director, budget, () => EnabledSettings(maxCallsPerHour), time);
        var host = new QaDirectorDeferredHost(() => service);
        var state = new QaAutonomousBrainPolicyState();
        var snap = TiSnap(1);
        var perception = Perception();

        _ = service.ShouldScheduleCall(snap, Config(), state, perception, out _, out _);
        DateTimeOffset end = time.GetUtcNow() + TimeSpan.FromHours(1);
        int scheduled = 0;

        while (time.GetUtcNow() < end)
        {
            snap = TiSnap(1);
            perception = Perception();
            if (service.ShouldScheduleCall(snap, Config(), state, perception, out var trigger, out var detail))
            {
                scheduled++;
                await host.TryRequestGoalAsync(Ctx(), snap, perception, Config(), state, CancellationToken.None);
                for (int i = 0; i < 50; i++)
                {
                    if (!host.IsCallInFlight(0))
                        break;
                    await Task.Delay(5);
                }

                if (trigger != QaDirectorTrigger.None)
                    state.DirectorLastCallUtc = time.GetUtcNow();
            }

            time.Advance(TimeSpan.FromMinutes(5));
            state.DirectorOutOfShotsLatch = true;
            state.DirectorObservedShotsAboveMin = false;
        }

        Assert.True(httpCalls <= maxCallsPerHour, $"httpCalls={httpCalls} scheduled={scheduled}");
        Assert.Equal(httpCalls, budget.Hourly.CallsInWindow);
    }

    static QaDirectorRuntimeSettings EnabledSettings(int maxCallsPerHour) =>
        new(true, maxCallsPerHour, 0, 200, 0);

    static QaAutonomousBrainConfig Config() => new() { MinShotStack = 5, ShotItemId = 1835 };

    static QaWorldSnapshot TiSnap(int level) => QaDirectorTestFixtures.TiSnap(level);

    static BotPerceptionSnapshot Perception(int level = 1, int shots = 0) =>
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
            Grounds = [new PerceptionGround("ti_gremlins", 1, 100, 0)],
            Places = ["Talking Island"],
            Plan = "hunt",
            Last10Min = new PerceptionLast10Min(0, 0, 0, 0),
            Failures = [],
        };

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

    sealed class FakeTimeProvider : TimeProvider
    {
        DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    sealed class CountingDirector(Action onCall) : IQaLlmDirector
    {
        public ValueTask<string?> RequestGoalJsonAsync(string compactUserJson, CancellationToken ct)
        {
            onCall();
            return ValueTask.FromResult<string?>("""{"kind":"HuntGround","huntingGroundId":"ti_gremlins"}""");
        }
    }

    static QaWorldSnapshot SnapWithHp(QaWorldSnapshot baseSnap, int curHp, int maxHp) =>
        new(
            baseSnap.SelfObjectId,
            baseSnap.X,
            baseSnap.Y,
            baseSnap.Z,
            curHp,
            maxHp,
            baseSnap.CurMp,
            baseSnap.MaxMp,
            baseSnap.Level,
            baseSnap.ClassId,
            baseSnap.Exp,
            baseSnap.Sp,
            baseSnap.InParty,
            baseSnap.ClanId,
            baseSnap.Inventory,
            baseSnap.ActiveQuests,
            baseSnap.CapturedAt);

    sealed class UnlimitedBudget : IQaDirectorBudget
    {
        public bool TryBeginCall(
            int maxCallsPerHour,
            long maxTokensPerHour,
            int maxCallsPerDay,
            long maxTokensPerDay,
            int estimatedTokens,
            out string? reason)
        {
            reason = null;
            return true;
        }

        public void CompleteSuccessfulCall(int promptTokens, int completionTokens) { }

        public void AddTokenUsage(int promptTokens, int completionTokens) { }

        public void AbortCall() { }

        public void AcknowledgeHttpCall() { }
    }

}
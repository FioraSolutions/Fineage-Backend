using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Director;
using Fineage.QaBots.Panel;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorSimulatedHourIntegrationTests
{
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

    static BotPerceptionSnapshot Perception(int shots = 0) =>
        new()
        {
            Id = "t",
            Why = "t",
            Self = new PerceptionSelf(1, 0, 100, 100, "stand", "none", 0, 10, 10, shots),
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

}
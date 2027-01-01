using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Supervisor;

public sealed class QaSupervisorFactoryTests
{
    [Fact]
    public void Unknown_supervisor_mode_fails_fast()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => QaSupervisorFactory.ParseMode("not-a-real-mode"));
        Assert.Contains("unknown FINEAGE_QA_SUPERVISOR", ex.Message, StringComparison.Ordinal);
    }
}

public sealed class QaSharedActivityTrackerTests
{
    [Fact]
    public void Passive_behavior_skips_displacement_stall()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaSharedActivityTracker();
        var ctx = TestContexts.Minimal(progress: 0, stepId: "rest");
        var snap = TestSnapshots.At(10, 10, level: 5, hp: 50);
        var behavior = new RestBehavior();
        var stall = TimeSpan.FromSeconds(30);

        tracker.CheckInvariant(ctx, snap, stall, QaActivityTrackerMode.SmokeProgressOnly, time);
        time.Advance(stall);
        Assert.Null(tracker.CheckSupervisorDisplacementStall(ctx, snap, behavior, stall, time));
    }

    [Fact]
    public void Dead_player_skips_displacement_stall()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaSharedActivityTracker();
        var ctx = TestContexts.Minimal(progress: 0, stepId: "fight");
        var snap = TestSnapshots.At(0, 0, level: 5, hp: 0);
        var behavior = new FightNpcBehavior();
        time.Advance(TimeSpan.FromSeconds(60));
        Assert.Null(tracker.CheckSupervisorDisplacementStall(ctx, snap, behavior, TimeSpan.FromSeconds(30), time));
    }

    [Fact]
    public void Oscillating_in_place_triggers_displacement_stall()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaSharedActivityTracker();
        var ctx = TestContexts.Minimal(progress: 0, stepId: "move");
        var behavior = new MoveToBehavior();
        var stall = TimeSpan.FromSeconds(30);

        tracker.CheckSupervisorDisplacementStall(ctx, TestSnapshots.At(0, 0), behavior, stall, time);
        tracker.CheckSupervisorDisplacementStall(ctx, TestSnapshots.At(30, 0), behavior, stall, time);
        tracker.CheckSupervisorDisplacementStall(ctx, TestSnapshots.At(0, 30), behavior, stall, time);
        time.Advance(stall);
        var signal = tracker.CheckSupervisorDisplacementStall(ctx, TestSnapshots.At(30, 0), behavior, stall, time);
        Assert.NotNull(signal);
        Assert.True(signal!.DisplacementFromWindowStart < 40);
    }

    [Fact]
    public void Soak_invariant_still_detects_injected_stall()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaSharedActivityTracker();
        var ctx = TestContexts.Minimal(progress: 1, stepId: "roam");
        var stall = TimeSpan.FromSeconds(2);
        var snap = TestSnapshots.At(100, 200, level: 5);

        Assert.Empty(tracker.CheckInvariant(ctx, snap, stall, QaActivityTrackerMode.SoakActivity, time));
        time.Advance(stall);
        var hits = tracker.CheckInvariant(ctx, snap, stall, QaActivityTrackerMode.SoakActivity, time).ToList();
        Assert.Single(hits);
        Assert.Contains("no soak activity", hits[0].Summary, StringComparison.Ordinal);
    }
}

public sealed class QaHighSignalRingBufferTests
{
    [Fact]
    public void Reject_remains_after_many_move_packets()
    {
        var high = new QaHighSignalRingBuffer();
        var protocol = new QaTraceRingBuffer();
        var at = DateTimeOffset.UtcNow;
        high.Record("reject", "move", "inbound Reject", at);
        for (int i = 0; i < 50; i++)
            protocol.Record("out", "MoveInput", $"hop={i}", at.AddMilliseconds(i));
        for (int i = 0; i < 19; i++)
            high.Record("behavior", "move_to", "ok", at.AddMilliseconds(100 + i));
        var snap = high.Snapshot();
        Assert.Contains(snap, e => e.Kind == "reject");
        Assert.True(snap.Count <= QaHighSignalRingBuffer.Capacity);
        Assert.True(protocol.Snapshot().Count > 0);
    }
}

public sealed class QaSupervisorHostTests
{
    [Fact]
    public async Task Hanging_supervisor_does_not_block_drain_and_cancels_in_flight()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var supervisor = new HangingSupervisor(gate.Task);
        await using var host = new QaSupervisorHost(QaSupervisorMode.Offline, supervisor, reproWriter: null);
        var request = QaSupervisorSamples.Request("displacement_stall");
        host.TryEnqueueDistinct(request, "k1");
        await host.DrainAsync(TimeSpan.FromMilliseconds(100), CancellationToken.None);
        Assert.Equal(0, host.UnfinishedEvaluationCount);
        Assert.True(host.CanceledInFlightCount >= 1);
    }

    [Fact]
    public async Task Throwing_supervisor_does_not_throw_to_caller()
    {
        string reproDir = Path.Combine(Path.GetTempPath(), "qa-supervisor-" + Guid.NewGuid().ToString("N"));
        var repro = new QaReproReportWriter(reproDir);
        var host = new QaSupervisorHost(QaSupervisorMode.Offline, new ThrowingSupervisor(), repro);
        host.TryEnqueueDistinct(QaSupervisorSamples.Request("oracle_mismatch", oracle: true), "oracle-key");
        await host.DrainAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.Equal(0, host.UnfinishedEvaluationCount);
        Assert.True(Directory.GetFiles(reproDir, "qa-repro-*.json").Length >= 1);
    }

    [Fact]
    public void Distinct_stall_and_oracle_findings_both_enqueue()
    {
        var host = new QaSupervisorHost(QaSupervisorMode.Offline, new OfflineHeuristicSupervisor(), reproWriter: null);
        var ctx = TestContexts.Minimal(0, "s1");
        var snap = TestSnapshots.At(0, 0);
        host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall"), QaSupervisorDedup.Key(
            new QaSupervisorTrigger("displacement_stall", "a", DateTimeOffset.UtcNow), 0, "s1", snap));
        host.TryEnqueueDistinct(
            QaSupervisorSamples.Request("oracle_mismatch", oracle: true),
            QaSupervisorDedup.Key(
                new QaSupervisorTrigger("oracle_mismatch", "b", DateTimeOffset.UtcNow), 0, "s1", snap));
        Assert.Equal(2, host.DistinctFindingCount);
    }

    [Fact]
    public void Duplicate_dedup_key_merges_without_second_enqueue()
    {
        var host = new QaSupervisorHost(QaSupervisorMode.Offline, new OfflineHeuristicSupervisor(), reproWriter: null);
        host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall"), "same");
        host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall"), "same");
        Assert.Equal(1, host.DistinctFindingCount);
        Assert.Equal(1, host.MergedDuplicateCount);
    }

}

public static class QaSupervisorSamples
{
    public static QaSupervisorAnomalyRequest Request(string triggerCode, int botId = 0, bool oracle = false) =>
        new()
        {
            RunId = "run-1",
            Commit = "deadbeef",
            Scenario = "test-scenario",
            Seed = 42,
            BotId = botId,
            Trigger = new QaSupervisorTrigger(triggerCode, "detail", DateTimeOffset.UtcNow),
            Snapshot = new QaSupervisorSnapshot(1, 0, 0, 0, 0, 1, 1, 1, 1, 0, false, null, 0, 0),
            HighSignalEvents = [],
            ProtocolTrace = [],
            Oracle = oracle
                ? new QaSupervisorOracleContext("assert_acis_kill_reward", "expected 10", "observed 9")
                : null
        };

    public static QaSupervisorAnomalyRequest RealisticDisplacementStall()
    {
        DateTimeOffset at = DateTimeOffset.UtcNow;
        return new QaSupervisorAnomalyRequest
        {
            RunId = "run-smoke-42",
            Commit = "cafebabefeedface",
            Scenario = "elf_forge_scene_02",
            Seed = 424242,
            BotId = 7,
            StepId = "grind_mob_wave",
            Behavior = "move_to",
            Trigger = new QaSupervisorTrigger(
                "displacement_stall",
                "no position change for 35s while move_to active",
                at),
            Snapshot = new QaSupervisorSnapshot(
                Level: 28,
                ClassId: 18,
                X: 86412,
                Y: -142251,
                Z: -1344,
                CurHp: 842,
                MaxHp: 910,
                CurMp: 120,
                MaxMp: 240,
                Adena: 128_450,
                InParty: false,
                ClanId: null,
                DeathsSession: 0,
                KillsSession: 12),
            HighSignalEvents =
            [
                new QaHighSignalEntry(at.AddSeconds(-28), "behavior", "move_to", "target npc_id=18328"),
                new QaHighSignalEntry(at.AddSeconds(-12), "behavior", "attack", "skill_id=3 hits=4"),
                new QaHighSignalEntry(at.AddSeconds(-5), "progress", "stall", "step grind_mob_wave unchanged")
            ],
            ProtocolTrace =
            [
                new QaTraceEntry(at.AddSeconds(-20), "out", "Action", "skill=3"),
                new QaTraceEntry(at.AddSeconds(-19), "in", "StatusUpdate", "hp=842"),
                new QaTraceEntry(at.AddSeconds(-6), "out", "ValidatePosition", "xyz unchanged")
            ]
        };
    }
}

public sealed class QaReproReportWriterTests
{
    [Fact]
    public async Task Artifact_guard_blocks_secrets_and_network_pii()
    {
        var writer = new QaReproReportWriter(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        var bad = new QaSupervisorReproDocument
        {
            DedupKey = "k",
            Classification = "inconclusive",
            Summary = "password=hunter2 qabot1234567 at 127.0.0.1",
            Request = QaSupervisorSamples.Request("x"),
            Response = new QaSupervisorResponse { Classification = "inconclusive", Summary = "x", Source = "offline" },
            HighSignalEvents = [],
            ProtocolTrace = []
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.TryWriteAsync(bad, CancellationToken.None));
    }

    [Fact]
    public async Task Fifty_bots_write_distinct_valid_json_files()
    {
        string dir = Path.Combine(Path.GetTempPath(), "qa-repro-fleet-" + Guid.NewGuid().ToString("N"));
        var writer = new QaReproReportWriter(dir);
        var tasks = Enumerable.Range(0, 50).Select(async botId =>
        {
            var doc = new QaSupervisorReproDocument
            {
                DedupKey = $"bot{botId}",
                Classification = "inconclusive",
                Summary = "ok",
                Request = QaSupervisorSamples.Request("displacement_stall", botId: botId),
                Response = new QaSupervisorResponse { Classification = "inconclusive", Summary = "ok", Source = "offline" },
                HighSignalEvents = [],
                ProtocolTrace = []
            };
            return await writer.TryWriteAsync(doc, CancellationToken.None);
        });
        var paths = await Task.WhenAll(tasks);
        Assert.Equal(50, paths.Count(p => p is not null));
        foreach (string? path in paths.Where(p => p is not null))
        {
            string json = await File.ReadAllTextAsync(path!);
            QaSupervisorArtifactGuard.ThrowIfForbiddenContent(json);
            Assert.StartsWith("{", json);
            Assert.EndsWith("}", json.TrimEnd());
        }
    }
}

public sealed class OfflineHeuristicSupervisorTests
{
    [Fact]
    public async Task Oracle_mismatch_is_server_bug_other_triggers_inconclusive()
    {
        var supervisor = new OfflineHeuristicSupervisor();
        var oracle = await supervisor.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("oracle_mismatch", oracle: true),
            CancellationToken.None);
        Assert.Equal("server_bug", oracle.Classification);
        var stall = await supervisor.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("displacement_stall"),
            CancellationToken.None);
        Assert.Equal("inconclusive", stall.Classification);
        var reject = await supervisor.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("unexpected_reject_storm"),
            CancellationToken.None);
        Assert.Equal("inconclusive", reject.Classification);
    }
}

public sealed class SmokeScenarioRegressionTests
{
    [Fact]
    public void Progress_invariant_outcome_unchanged_for_idle_progress_counter()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaSharedActivityTracker();
        var ctx = TestContexts.Minimal(progress: 0, stepId: "grind");
        ctx.Scenario.ProgressStallSeconds = 30;
        var snap = TestSnapshots.At(1, 2, level: 3);
        var stall = TimeSpan.FromSeconds(30);
        Assert.Empty(tracker.CheckInvariant(ctx, snap, stall, QaActivityTrackerMode.SmokeProgressOnly, time));
        time.Advance(TimeSpan.FromSeconds(31));
        var findings = tracker.CheckInvariant(ctx, snap, stall, QaActivityTrackerMode.SmokeProgressOnly, time).ToList();
        Assert.Single(findings);
        Assert.Equal("progress_stall", findings[0].ErrorCode);
    }
}

sealed class HangingSupervisor : IAiSupervisor
{
    readonly Task _hang;

    public HangingSupervisor(Task hang) => _hang = hang;

    public async ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(
        QaSupervisorAnomalyRequest request,
        CancellationToken ct)
    {
        await _hang.WaitAsync(ct).ConfigureAwait(false);
        return new QaSupervisorResponse { Classification = "inconclusive", Summary = "never", Source = "offline" };
    }
}

sealed class ThrowingSupervisor : IAiSupervisor
{
    public ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(
        QaSupervisorAnomalyRequest request,
        CancellationToken ct) =>
        throw new InvalidOperationException("boom");
}

static class TestSnapshots
{
    public static QaWorldSnapshot At(int x, int y, int level = 1, int hp = 100) =>
        new(
            1,
            x,
            y,
            0,
            hp,
            Math.Max(hp, 1),
            50,
            50,
            level,
            0,
            0L,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, level),
            [],
            DateTimeOffset.UtcNow);
}

static class TestContexts
{
    public static QaBehaviorContext Minimal(long progress, string stepId)
    {
        var scenario = new QaScenario { Name = "test", ProgressStallSeconds = 30 };
        var load = new LoadScenario { BotCount = 1 };
        var stats = new BotStats { BotId = 0 };
        var bot = new FineageBotClient(load, 0, stats, new BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer());
        var ctx = new QaBehaviorContext(scenario, bot, channel, new Random(1), new QaInventoryLedger())
        {
            CurrentStepId = stepId,
            CurrentStep = new QaScenarioStep { Id = stepId, Behavior = "test" },
            ProgressCounter = progress
        };
        return ctx;
    }
}
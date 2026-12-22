using Fineage.Security.Gameplay;
using Xunit;

namespace Fineage.Security.Gameplay.Tests;

public sealed class GameplaySecurityIngestionTests
{
    [Fact]
    public void TryPublish_stays_non_blocking_when_queue_is_full()
    {
        using var pipeline = new GameplaySecurityIngestionPipeline(new RecordingObserver(), queueCapacity: 8);
        const int total = 2000;
        long start = Environment.TickCount64;
        for (int i = 0; i < total; i++)
        {
            pipeline.TryPublish(SampleEvent(i + 1_000, GameplaySecurityEventKind.MovementAnomaly));
        }

        long elapsed = Environment.TickCount64 - start;
        Assert.True(elapsed < 2_000, $"publish path must stay non-blocking (took {elapsed}ms)");
        Assert.Equal(total, pipeline.Counters.Accepted + pipeline.Counters.DroppedFull);
    }

    [Fact]
    public void Pipeline_processes_events_on_worker()
    {
        var observer = new RecordingObserver();
        using var pipeline = new GameplaySecurityIngestionPipeline(observer, queueCapacity: 64);
        pipeline.Start();
        for (int i = 0; i < 20; i++)
            pipeline.TryPublish(SampleEvent(i + 1_000, GameplaySecurityEventKind.CombatAnomaly));

        Assert.True(SpinWaitUntil(() => pipeline.Counters.Processed >= 20, TimeSpan.FromSeconds(3)));
        Assert.True(observer.Count >= 20);
    }

    static GameplaySecurityEvent SampleEvent(long ms, GameplaySecurityEventKind kind) =>
        new(ms, 42, "acct", kind, "reason_code", "detail=test", command: "attack_request");

    static bool SpinWaitUntil(Func<bool> predicate, TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
                return true;
            Thread.Sleep(10);
        }

        return predicate();
    }

    sealed class RecordingObserver : IGameplaySecurityObserver
    {
        public int Count;
        public void OnGameplaySecurityEvent(in GameplaySecurityEvent securityEvent) =>
            Interlocked.Increment(ref Count);
    }
}
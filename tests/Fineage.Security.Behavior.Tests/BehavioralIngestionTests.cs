using Fineage.Security.Behavior;
using Xunit;

namespace Fineage.Security.Behavior.Tests;

public sealed class BehavioralIngestionTests
{
    [Fact]
    public void TryPublish_records_metrics_without_blocking_when_backlogged()
    {
        using var pipeline = new BehavioralObservationPipeline(new RecordingObserver(), queueCapacity: 8);
        const int total = 2000;
        long start = Environment.TickCount64;
        for (int i = 0; i < total; i++)
        {
            pipeline.TryPublish(BehavioralGameplayEvent.Create(
                i,
                1,
                "acct",
                BehavioralGameplayEventKind.MoveStart,
                i,
                i,
                0));
        }

        long elapsed = Environment.TickCount64 - start;
        Assert.True(elapsed < 2_000, $"publish path must stay non-blocking (took {elapsed}ms)");
        Assert.Equal(total, pipeline.Counters.Accepted + pipeline.Counters.DroppedFull);
    }

    [Fact]
    public void Pipeline_processes_events_on_worker()
    {
        var observer = new RecordingObserver();
        using var pipeline = new BehavioralObservationPipeline(observer, queueCapacity: 64);
        pipeline.Start();
        for (int i = 0; i < 20; i++)
        {
            pipeline.TryPublish(BehavioralGameplayEvent.Create(
                i * 1200L,
                42,
                "acct",
                BehavioralGameplayEventKind.AttackIntent,
                0,
                0,
                0,
                99));
        }

        Assert.True(SpinWaitUntil(() => pipeline.Counters.Processed >= 20, TimeSpan.FromSeconds(3)));
    }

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

    sealed class RecordingObserver : IBehavioralRiskObserver
    {
        public int Count;
        public void OnRiskObserved(BehavioralRiskObservation observation) => Interlocked.Increment(ref Count);
    }
}
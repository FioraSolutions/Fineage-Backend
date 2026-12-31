using Fineage.QaBots.Invariants;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class SoakActivityTrackerFaultInjectionTests
{
    [Fact]
    public void Injected_stall_triggers_soak_activity_finding()
    {
        var tracker = new SoakActivityTracker();
        var stall = TimeSpan.FromSeconds(2);
        var t0 = DateTimeOffset.UtcNow;
        var snap = SnapshotAt(100, 200, level: 5);

        Assert.Empty(tracker.Record(0, progressCounter: 1, snap, stall, t0, "roam"));

        var stuck = SnapshotAt(100, 200, level: 5);
        var hits = tracker.Record(0, progressCounter: 1, stuck, stall, t0 + stall, "roam").ToList();
        Assert.Single(hits);
        Assert.Contains("no soak activity", hits[0].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Movement_resets_stall_timer()
    {
        var tracker = new SoakActivityTracker();
        var stall = TimeSpan.FromSeconds(5);
        var t0 = DateTimeOffset.UtcNow;
        tracker.Record(1, 0, SnapshotAt(0, 0, 1), stall, t0, "a");
        Assert.Empty(tracker.Record(1, 0, SnapshotAt(80, 0, 1), stall, t0 + TimeSpan.FromSeconds(2), "a"));
        Assert.Empty(tracker.Record(1, 0, SnapshotAt(80, 0, 1), stall, t0 + TimeSpan.FromSeconds(4), "a"));
    }

    static QaWorldSnapshot SnapshotAt(int x, int y, int level) =>
        new(
            1,
            x,
            y,
            0,
            100,
            100,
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
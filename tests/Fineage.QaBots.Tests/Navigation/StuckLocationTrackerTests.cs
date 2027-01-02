using Fineage.QaBots.Navigation;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class StuckLocationTrackerTests
{
    [Fact]
    public void Repeated_stuck_in_bucket_records_oscillation()
    {
        var store = new NavigationHotspotStore(bucketSize: 256, maxBuckets: 16);
        var tracker = new StuckLocationTracker(store, "scout");
        DateTimeOffset t = DateTimeOffset.UtcNow;
        tracker.RecordStuck(1000, 2000, 0, "stuck_recovery", at: t);
        tracker.RecordStuck(1010, 2010, 0, "stuck_recovery", at: t.AddSeconds(10));
        tracker.RecordStuck(1020, 2020, 0, "stuck_recovery", at: t.AddSeconds(20));

        StuckHotspotQueryResult q = store.Query(new StuckHotspotQuery());
        Assert.True(q.Summary.TotalStuckEvents >= 4);
        Assert.Contains(q.Hotspots.SelectMany(h => h.Reasons.Keys), r => r == "oscillation");
    }

    [Fact]
    public void NotifyRecovered_updates_pending_sample()
    {
        var store = new NavigationHotspotStore();
        var tracker = new StuckLocationTracker(store, "bot-1");
        tracker.RecordStuck(500, 500, -100, "leg_failed", at: DateTimeOffset.UtcNow);
        tracker.NotifyRecovered();
        StuckHotspotQueryResult q = store.Query(new StuckHotspotQuery());
        Assert.Equal(1, q.Hotspots[0].RecoveredCount);
        Assert.Equal(1.0, q.Hotspots[0].RecoveryRate);
    }
}
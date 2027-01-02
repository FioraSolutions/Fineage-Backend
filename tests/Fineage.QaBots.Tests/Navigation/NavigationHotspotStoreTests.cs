using Fineage.QaBots.Navigation;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class NavigationHotspotStoreTests
{
    [Fact]
    public void Buckets_aggregate_count_reasons_and_recovery_rate()
    {
        var store = new NavigationHotspotStore(bucketSize: 256, maxBuckets: 32);
        DateTimeOffset t0 = DateTimeOffset.UtcNow;
        long id = store.Record(new StuckLocationSample(0, 83400, 147900, -3400, 22, 22, "alpha", "stuck_recovery", t0, false));
        store.Record(new StuckLocationSample(0, 83450, 147950, -3400, 22, 22, "alpha", "stuck_recovery", t0.AddSeconds(1), false));
        Assert.True(store.MarkRecovered(id));

        StuckHotspotQueryResult q = store.Query(new StuckHotspotQuery(SinceMinutes: 1440, MinCount: 1, Limit: 10));
        Assert.Equal(2, q.Summary.TotalStuckEvents);
        Assert.Equal(0.5, q.Summary.RecoveryRate, precision: 3);
        Assert.Single(q.Hotspots);
        Assert.Equal(2, q.Hotspots[0].Count);
        Assert.Equal(1, q.Hotspots[0].RecoveredCount);
        Assert.Equal("22_22", q.Hotspots[0].Tile);
        Assert.Equal("stuck_recovery", q.Hotspots[0].TopReason);
    }

    [Fact]
    public void Query_honors_sinceMinutes_minCount_and_limit()
    {
        var store = new NavigationHotspotStore(bucketSize: 128, maxBuckets: 64);
        DateTimeOffset old = DateTimeOffset.UtcNow.AddHours(-48);
        DateTimeOffset recent = DateTimeOffset.UtcNow.AddMinutes(-5);
        store.Record(new StuckLocationSample(0, 100, 100, 0, 20, 20, "b", "stuck_recovery", old, false));
        store.Record(new StuckLocationSample(0, 500, 500, 0, 20, 20, "b", "stuck_recovery", recent, false));
        store.Record(new StuckLocationSample(0, 510, 505, 0, 20, 20, "b", "stuck_recovery", recent, false));

        var filtered = store.Query(new StuckHotspotQuery(SinceMinutes: 60, MinCount: 2, Limit: 1));
        Assert.Equal(3, filtered.Summary.TotalStuckEvents);
        Assert.Single(filtered.Hotspots);
        Assert.True(filtered.Hotspots[0].Count >= 2);
    }

    [Fact]
    public void Lru_evicts_oldest_bucket_when_over_cap()
    {
        var store = new NavigationHotspotStore(bucketSize: 256, maxBuckets: 2);
        DateTimeOffset t = DateTimeOffset.UtcNow;
        store.Record(new StuckLocationSample(0, 0, 0, 0, 20, 20, "b", "a", t, false));
        store.Record(new StuckLocationSample(0, 300, 0, 0, 20, 20, "b", "a", t.AddSeconds(1), false));
        store.Record(new StuckLocationSample(0, 600, 0, 0, 20, 20, "b", "a", t.AddSeconds(2), false));

        StuckHotspotQueryResult q = store.Query(new StuckHotspotQuery(1440, 1, 10));
        Assert.Equal(2, q.Hotspots.Count);
        Assert.DoesNotContain(q.Hotspots, h => h.CentroidX == 0);
    }

    [Fact]
    public void Clear_resets_counters()
    {
        var store = new NavigationHotspotStore();
        store.Record(new StuckLocationSample(0, 1, 2, 3, 20, 20, "b", "x", DateTimeOffset.UtcNow, false));
        store.Clear();
        StuckHotspotQueryResult q = store.Query(new StuckHotspotQuery());
        Assert.Empty(q.Hotspots);
        Assert.Equal(0, q.Summary.TotalStuckEvents);
    }
}
using Fineage.Net.Host;
using Fineage.Testing;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class BoundedKeyedLimiterTests
{
    [Fact]
    public void Hundred_thousand_unique_keys_stay_within_capacity()
    {
        var limiter = new BoundedKeyedLimiter(capacity: 1024);
        for (int i = 0; i < 100_000; i++)
        {
            BoundedKeyedLimiterLease? lease = limiter.TryAcquire($"key-{i}", limit: 1);
            Assert.NotNull(lease);
            lease!.Dispose();
        }

        Assert.True(limiter.KeyCount <= 1024);
    }

    [Fact]
    public void Concurrent_limit_per_key_is_enforced()
    {
        var limiter = new BoundedKeyedLimiter(64);
        BoundedKeyedLimiterLease? first = limiter.TryAcquire("alpha", 2);
        BoundedKeyedLimiterLease? second = limiter.TryAcquire("alpha", 2);
        BoundedKeyedLimiterLease? third = limiter.TryAcquire("alpha", 2);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Null(third);
        first!.Dispose();
        BoundedKeyedLimiterLease? fourth = limiter.TryAcquire("alpha", 2);
        Assert.NotNull(fourth);
        second!.Dispose();
        fourth!.Dispose();
    }

    [Fact]
    public void Fixed_window_limit_blocks_after_max_events()
    {
        var clock = new FakeTimeProvider();
        var limiter = new BoundedKeyedLimiter(64);
        Assert.True(limiter.TryConsume(clock, "alpha", limit: 2, TimeSpan.FromMinutes(1)));
        Assert.True(limiter.TryConsume(clock, "alpha", limit: 2, TimeSpan.FromMinutes(1)));
        Assert.False(limiter.TryConsume(clock, "alpha", limit: 2, TimeSpan.FromMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(limiter.TryConsume(clock, "alpha", limit: 2, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void TryConsumeAll_at_capacity_does_not_drop_existing_planned_keys()
    {
        var clock = new FakeTimeProvider();
        var limiter = new BoundedKeyedLimiter(capacity: 2);
        TimeSpan window = TimeSpan.FromMinutes(5);
        Assert.True(limiter.TryConsume(clock, "keep", limit: 10, window));
        Assert.True(limiter.TryConsume(clock, "evict-me", limit: 10, window));
        var rules = new[]
        {
            new BoundedKeyedLimiter.WindowLimit("keep", 10),
            new BoundedKeyedLimiter.WindowLimit("fresh", 10),
        };
        Assert.True(limiter.TryConsumeAll(clock, rules, window));
        Assert.Equal(2, limiter.KeyCount);
        Assert.True(limiter.TryConsume(clock, "keep", limit: 10, window));
        Assert.True(limiter.TryConsume(clock, "fresh", limit: 10, window));
    }

    [Fact]
    public void TryConsumeAll_merges_duplicate_keys_to_strictest_limit()
    {
        var clock = new FakeTimeProvider();
        var limiter = new BoundedKeyedLimiter(8);
        TimeSpan window = TimeSpan.FromMinutes(1);
        var rules = new[]
        {
            new BoundedKeyedLimiter.WindowLimit("dup", 3),
            new BoundedKeyedLimiter.WindowLimit("dup", 1),
        };
        Assert.True(limiter.TryConsumeAll(clock, rules, window));
        Assert.False(limiter.TryConsumeAll(clock, rules, window));
    }

    [Fact]
    public void Expired_windows_use_per_entry_duration_not_global_ttl()
    {
        var clock = new FakeTimeProvider();
        var limiter = new BoundedKeyedLimiter(8);
        Assert.True(limiter.TryConsume(clock, "short", limit: 1, TimeSpan.FromSeconds(10)));
        Assert.True(limiter.TryConsume(clock, "long", limit: 1, TimeSpan.FromMinutes(10)));
        clock.Advance(TimeSpan.FromSeconds(11));
        Assert.True(limiter.TryConsume(clock, "short", limit: 1, TimeSpan.FromSeconds(10)));
        Assert.True(limiter.TryConsume(clock, "long", limit: 2, TimeSpan.FromMinutes(10)));
        Assert.False(limiter.TryConsume(clock, "long", limit: 2, TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void Ten_thousand_acquire_release_cycles_leave_zero_keys()
    {
        var limiter = new BoundedKeyedLimiter(64);
        for (int i = 0; i < 10_000; i++)
        {
            BoundedKeyedLimiterLease? lease = limiter.TryAcquire("loopback", limit: 100);
            Assert.NotNull(lease);
            lease!.Dispose();
        }

        Assert.Equal(0, limiter.KeyCount);
        Assert.NotNull(limiter.TryAcquire("loopback", 1));
    }
}
using Fineage.Net.Host;
using Fineage.Net.Tests.Testing;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class BoundedKeyedLimiterTests
{
    [Fact]
    public void Hundred_thousand_unique_keys_stay_within_capacity()
    {
        var clock = new FakeTimeProvider();
        var limiter = new BoundedKeyedLimiter(capacity: 1024, TimeSpan.FromMinutes(10), clock);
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
        var limiter = new BoundedKeyedLimiter(64, TimeSpan.FromMinutes(1), TimeProvider.System);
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
    public void Ten_thousand_acquire_release_cycles_leave_zero_keys()
    {
        var limiter = new BoundedKeyedLimiter(64, TimeSpan.FromMinutes(1), TimeProvider.System);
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
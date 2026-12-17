using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class BoundedKeyedLruCacheTests
{
    [Fact]
    public void Evicts_lru_when_at_capacity()
    {
        var cache = new BoundedKeyedLruCache<object>(2);
        cache.GetOrAdd("a", static () => new object());
        cache.GetOrAdd("b", static () => new object());
        cache.GetOrAdd("c", static () => new object());
        Assert.Equal(2, cache.KeyCount);
    }

    [Fact]
    public void Hundred_thousand_distinct_keys_stay_within_capacity()
    {
        var cache = new BoundedKeyedLruCache<object>(1000);
        for (int i = 0; i < 100_000; i++)
            cache.GetOrAdd($"k-{i}", static () => new object());
        Assert.True(cache.KeyCount <= 1000);
    }
}
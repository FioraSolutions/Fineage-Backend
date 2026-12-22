using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class KdfBudgetTests
{
    [Fact]
    public void Rejects_when_in_flight_cap_reached()
    {
        var kdf = new KdfBudget(new KdfBudgetSettings(maxInFlight: 2));
        Assert.True(kdf.TryAcquire(out var first));
        Assert.True(kdf.TryAcquire(out var second));
        Assert.False(kdf.TryAcquire(out _));
        Assert.Equal(2, kdf.PeakConcurrency);
        first!.Dispose();
        Assert.True(kdf.TryAcquire(out var third));
        second!.Dispose();
        third!.Dispose();
    }
}
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class AppearingRateGateTests
{
    [Fact]
    public void Excess_appearing_requests_in_one_window_are_dropped()
    {
        int now = 100_000;
        var gate = new AppearingRateGate(tickMs: () => now);
        for (int i = 0; i < AppearingRateGate.DefaultMaxPerWindow; i++)
            Assert.True(gate.TryConsume());

        Assert.False(gate.TryConsume());
    }

    [Fact]
    public void Appearing_window_resets_after_interval()
    {
        int now = 200_000;
        var gate = new AppearingRateGate(tickMs: () => now);
        for (int i = 0; i < AppearingRateGate.DefaultMaxPerWindow; i++)
            Assert.True(gate.TryConsume());
        Assert.False(gate.TryConsume());

        now += AppearingRateGate.DefaultWindowMs + 1;
        Assert.True(gate.TryConsume());
    }
}
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class PingRateGateTests
{
    [Fact]
    public void Excess_pings_in_one_second_are_dropped()
    {
        int tick = 0;
        var gate = new PingRateGate(maxPerSecond: 3, tickMs: () => tick);

        Assert.True(gate.TryConsume());
        Assert.True(gate.TryConsume());
        Assert.True(gate.TryConsume());
        Assert.False(gate.TryConsume());

        tick += 1000;
        Assert.True(gate.TryConsume());
    }
}
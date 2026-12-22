using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class MessageRateGateTests
{
    [Fact]
    public void Allows_up_to_max_per_window_and_rejects_the_next()
    {
        var gate = new MessageRateGate(3, () => 0);
        Assert.True(gate.TryConsume());
        Assert.True(gate.TryConsume());
        Assert.True(gate.TryConsume());
        Assert.False(gate.TryConsume());
    }

    [Fact]
    public void Window_reset_allows_another_burst()
    {
        int tick = 0;
        var gate = new MessageRateGate(2, () => tick);
        Assert.True(gate.TryConsume());
        Assert.True(gate.TryConsume());
        Assert.False(gate.TryConsume());

        tick = 1000;
        Assert.True(gate.TryConsume());
        Assert.True(gate.TryConsume());
        Assert.False(gate.TryConsume());
    }

    [Fact]
    public void Window_boundary_at_exactly_one_second_rolls_forward()
    {
        int tick = 500;
        var gate = new MessageRateGate(1, () => tick);
        Assert.True(gate.TryConsume());
        Assert.False(gate.TryConsume());

        tick = 1500;
        Assert.True(gate.TryConsume());
    }
}
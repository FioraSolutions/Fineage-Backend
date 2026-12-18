using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Net.Tests;

public sealed class EconomyOpcodeRateGateTests
{
    [Fact]
    public void Economy_burst_cap_rejects_after_limit()
    {
        var gate = new EconomyOpcodeRateGate();
        for (int i = 0; i < EconomyOpcodeRateGate.MaxEconomyMessagesPerSecond; i++)
            Assert.True(gate.TryConsume(NetOpcode.DestroyItemRequest));
        Assert.False(gate.TryConsume(NetOpcode.DestroyItemRequest));
    }

    [Fact]
    public void Non_economy_opcode_is_not_counted()
    {
        var gate = new EconomyOpcodeRateGate();
        for (int i = 0; i < EconomyOpcodeRateGate.MaxEconomyMessagesPerSecond + 5; i++)
            Assert.True(gate.TryConsume(NetOpcode.MoveInput));
        Assert.True(gate.TryConsume(NetOpcode.DestroyItemRequest));
    }
}
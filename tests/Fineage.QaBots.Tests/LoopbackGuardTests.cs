using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class LoopbackGuardTests
{
    [Fact]
    public void Refuses_public_ip()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => QaLoopbackGuard.RefuseNonLoopback("8.8.8.8", "test"));
        Assert.Contains("loopback", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Allows_ipv4_loopback()
    {
        QaLoopbackGuard.RefuseNonLoopback("127.0.0.1", "test");
    }
}
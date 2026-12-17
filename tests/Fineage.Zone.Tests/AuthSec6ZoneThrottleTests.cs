using System.Net;
using System.Net.Sockets;
using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// ZoneAuth uses the same <see cref="AuthThrottlePolicy"/> as Login (see <c>SessionLifecyclePacketHandler.OnAuthAsync</c>).
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
public sealed class AuthSec6ZoneThrottleTests
{
    [Fact]
    public async Task Zone_auth_throttle_rejects_after_failures_on_the_peer_ip()
    {
        var settings = new AuthThrottleSettings(256, 300, maxFailuresBeforeReject: 2, delayMillisecondsPerFailure: 0, maxDelayMilliseconds: 0);
        var throttle = new AuthThrottlePolicy(settings, TimeProvider.System);
        var remote = new IPEndPoint(IPAddress.Loopback, 0);
        throttle.RegisterFailure(remote, "zone-account");
        throttle.RegisterFailure(remote, "zone-account");

        var verdict = await throttle.EvaluateBeforeAttemptAsync(remote, "zone-account", default);
        Assert.Equal(AuthThrottleVerdict.Reject, verdict);
    }

    [Fact]
    public async Task Zone_auth_invalid_credentials_closes_tcp_connection()
    {
        using var timeout = NetTestDeadline.Exchange();
        await NetZoneHost.WithSessionAsync(async session =>
        {
            await session.HelloAsync(timeout.Token);
            HandoffTicket ticket = session.Ticket("hero", "HeroOne");

            string code = await session.RefusalCodeAsync(
                NetOpcode.ZoneAuth,
                NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = "hero", Token = ticket.Token + "x" }),
                timeout.Token);
            Assert.Equal("invalid_credentials", code);

            PacketEnvelope? afterClose = await NetFraming.ReadAsync(session.Stream, timeout.Token);
            Assert.Null(afterClose);
        });
    }
}
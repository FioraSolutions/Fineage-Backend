using System.Net;
using System.Net.Sockets;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// ZoneAuth uses the same <see cref="AuthThrottlePolicy"/> as Login (see <c>SessionLifecyclePacketHandler.OnAuthAsync</c>).
/// </summary>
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
}
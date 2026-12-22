using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

static class ZoneTestAuth
{
    public static AuthThrottlePolicy Policy(TimeProvider? time = null) =>
        new(AuthThrottleSettings.Standard, time ?? TimeProvider.System);
}
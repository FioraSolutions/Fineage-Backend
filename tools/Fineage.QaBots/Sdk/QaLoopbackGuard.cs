using System.Net;

namespace Fineage.QaBots.Sdk;

public static class QaLoopbackGuard
{
    public static void RefuseNonLoopback(string host, string context)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new InvalidOperationException($"{context}: host is empty.");
        if (!IPAddress.TryParse(host.Trim(), out IPAddress? address))
        {
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                return;
            throw new InvalidOperationException(
                $"{context}: host '{host}' is not a loopback IP literal; only 127.0.0.1 or ::1 are allowed.");
        }

        if (!IPAddress.IsLoopback(address))
        {
            throw new InvalidOperationException(
                $"{context}: host '{host}' is not loopback; QA bots may connect only to the local stack.");
        }
    }
}
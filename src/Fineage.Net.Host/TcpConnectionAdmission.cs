using System.Net;
using System.Net.Sockets;
using Fineage.Accounts.Security;

namespace Fineage.Net.Host;

/// <summary>Per-IP and per-subnet concurrent connection gates on a shared <see cref="BoundedKeyedLimiter"/>.</summary>
public sealed class TcpConnectionAdmission
{
    readonly BoundedKeyedLimiter _limiter;
    readonly int _maxPerIp;
    readonly int _maxPerSubnet;

    public TcpConnectionAdmission(BoundedKeyedLimiter limiter, TcpConnectionAdmissionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _limiter = limiter;
        _maxPerIp = settings.MaxConcurrentPerIp;
        _maxPerSubnet = settings.MaxConcurrentPerSubnet;
    }

    public BoundedKeyedLimiter Limiter => _limiter;

    /// <summary>
    /// Tries to admit one connection from <paramref name="client"/>. Disposes the client and returns null on refusal.
    /// </summary>
    public TcpConnectionAdmissionLease? TryAdmit(TcpClient client, string endpoint, EndPoint remote)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrEmpty(endpoint);
        ArgumentNullException.ThrowIfNull(remote);

        if (!TcpPeerKeys.TryGetLimiterKeys(remote, out string ipKey, out string subnetKey))
        {
            NetHostLog.Error($"tcp_admission_rejected endpoint={endpoint}: reason=remote_not_ip remote={remote}");
            client.Dispose();
            return null;
        }

        BoundedKeyedLimiterLease? ipLease = _limiter.TryAcquire(ipKey, _maxPerIp);
        if (ipLease == null)
        {
            SecurityEventLog.Write(
                SecurityEvent.ConnectionAdmissionRejected(
                    SecurityEventSurfaces.NetHost,
                    remote,
                    $"{endpoint}:ip_concurrency_limit"));
            client.Dispose();
            return null;
        }

        BoundedKeyedLimiterLease? subnetLease = _limiter.TryAcquire(subnetKey, _maxPerSubnet);
        if (subnetLease == null)
        {
            SecurityEventLog.Write(
                SecurityEvent.ConnectionAdmissionRejected(
                    SecurityEventSurfaces.NetHost,
                    remote,
                    $"{endpoint}:subnet_concurrency_limit"));
            ipLease.Dispose();
            client.Dispose();
            return null;
        }

        return new TcpConnectionAdmissionLease(client, ipLease, subnetLease);
    }
}

public sealed class TcpConnectionAdmissionLease : IDisposable
{
    readonly TcpClient _client;
    BoundedKeyedLimiterLease _ipLease;
    BoundedKeyedLimiterLease _subnetLease;

    internal TcpConnectionAdmissionLease(
        TcpClient client,
        BoundedKeyedLimiterLease ipLease,
        BoundedKeyedLimiterLease subnetLease)
    {
        _client = client;
        _ipLease = ipLease;
        _subnetLease = subnetLease;
    }

    public TcpClient Client => _client;

    public void Dispose()
    {
        _subnetLease.Dispose();
        _ipLease.Dispose();
    }
}
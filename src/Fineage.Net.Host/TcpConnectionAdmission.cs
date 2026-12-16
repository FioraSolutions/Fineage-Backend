using System.Net;
using System.Net.Sockets;

namespace Fineage.Net.Host;

/// <summary>Per-IP and per-subnet concurrent connection gates on a shared <see cref="BoundedKeyedLimiter"/>.</summary>
public sealed class TcpConnectionAdmission
{
    readonly BoundedKeyedLimiter _limiter;
    readonly int _maxPerIp;
    readonly int _maxPerSubnet;

    public TcpConnectionAdmission(BoundedKeyedLimiter limiter, int maxPerIp, int maxPerSubnet)
    {
        if (maxPerIp < 1)
            throw new ArgumentOutOfRangeException(nameof(maxPerIp));
        if (maxPerSubnet < 1)
            throw new ArgumentOutOfRangeException(nameof(maxPerSubnet));
        _limiter = limiter;
        _maxPerIp = maxPerIp;
        _maxPerSubnet = maxPerSubnet;
    }

    public static TcpConnectionAdmission CreateDefault(BoundedKeyedLimiter limiter) =>
        new(limiter, TcpConnectionAdmissionSettings.MaxConcurrentPerIp, TcpConnectionAdmissionSettings.MaxConcurrentPerSubnet);

    internal static TcpConnectionAdmission CreateForTests(BoundedKeyedLimiter limiter, int maxPerIp, int maxPerSubnet) =>
        new(limiter, maxPerIp, maxPerSubnet);

    public BoundedKeyedLimiter Limiter => _limiter;

    /// <summary>
    /// Tries to admit one connection from <paramref name="client"/>. Disposes the client and returns null on refusal.
    /// </summary>
    public TcpConnectionAdmissionLease? TryAdmit(TcpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);

        EndPoint? remote = client.Client.RemoteEndPoint;
        if (remote == null)
        {
            client.Dispose();
            return null;
        }

        string ipKey = TcpPeerKeys.IpKey(remote);
        string subnetKey = TcpPeerKeys.SubnetKey(remote);

        BoundedKeyedLimiterLease? ipLease = _limiter.TryAcquire(ipKey, _maxPerIp);
        if (ipLease == null)
        {
            client.Dispose();
            return null;
        }

        BoundedKeyedLimiterLease? subnetLease = _limiter.TryAcquire(subnetKey, _maxPerSubnet);
        if (subnetLease == null)
        {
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
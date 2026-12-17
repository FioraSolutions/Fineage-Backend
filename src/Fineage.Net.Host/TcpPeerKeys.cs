using System.Net;
using System.Net.Sockets;

namespace Fineage.Net.Host;

/// <summary>Stable limiter keys for a accepted <see cref="TcpClient"/>.</summary>
public static class TcpPeerKeys
{
    public static bool TryGetLimiterKeys(IPAddress? address, out string ipKey, out string subnetKey)
    {
        if (address == null)
        {
            ipKey = "";
            subnetKey = "";
            return false;
        }

        return TryGetLimiterKeys(new IPEndPoint(address, 0), out ipKey, out subnetKey);
    }

    public static bool TryGetLimiterKeys(EndPoint remote, out string ipKey, out string subnetKey)
    {
        ipKey = "";
        subnetKey = "";
        if (remote is not IPEndPoint ip)
            return false;

        try
        {
            ipKey = IpKey(ip);
            subnetKey = SubnetKey(ip);
            return true;
        }
        catch (InvalidOperationException)
        {
            ipKey = "";
            subnetKey = "";
            return false;
        }
    }

    public static string IpKey(EndPoint remote)
    {
        if (remote is not IPEndPoint ip)
            throw new InvalidOperationException($"tcp_peer_remote_not_ip: endpoint={remote}");
        IPAddress address = ip.Address;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => $"v4:{address}",
            AddressFamily.InterNetworkV6 => $"v6:{address}",
            _ => throw new InvalidOperationException($"tcp_peer_unsupported_family: family={address.AddressFamily}")
        };
    }

    public static string SubnetKey(EndPoint remote)
    {
        if (remote is not IPEndPoint ip)
            throw new InvalidOperationException($"tcp_peer_remote_not_ip: endpoint={remote}");
        IPAddress address = ip.Address;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            if (bytes.Length != 4)
                throw new InvalidOperationException($"tcp_peer_ipv4_bad_length: length={bytes.Length}");
            bytes[3] = 0;
            return $"v4net:{new IPAddress(bytes)}";
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (bytes.Length != 16)
                throw new InvalidOperationException($"tcp_peer_ipv6_bad_length: length={bytes.Length}");
            for (int i = 8; i < 16; i++)
                bytes[i] = 0;
            return $"v6net:{new IPAddress(bytes)}";
        }

        throw new InvalidOperationException($"tcp_peer_unsupported_family: family={address.AddressFamily}");
    }
}
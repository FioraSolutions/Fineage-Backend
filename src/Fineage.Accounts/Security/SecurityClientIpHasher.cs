using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Fineage.Accounts.Security;

/// <summary>HMAC-SHA256 over canonical client IP bytes for security events. Raw IPs never appear in log output.</summary>
public sealed class SecurityClientIpHasher
{
    readonly byte[] _key;

    public SecurityClientIpHasher(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < SecurityEventConfiguration.MinIpKeyBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(key),
                key.Length,
                $"IP hash key must be at least {SecurityEventConfiguration.MinIpKeyBytes} bytes.");
        }

        _key = key.ToArray();
    }

    public static SecurityClientIpHasher LoadRequiredFromEnvironment() =>
        new(SecurityEventConfiguration.ReadRequiredIpKeyBytes());

    public string HashEndPoint(EndPoint remote)
    {
        ArgumentNullException.ThrowIfNull(remote);
        return HashCanonical(CanonicalIp(remote));
    }

    public string HashCanonical(string canonicalIp)
    {
        if (string.IsNullOrWhiteSpace(canonicalIp))
            throw new ArgumentException("Canonical client IP is required.", nameof(canonicalIp));

        byte[] data = Encoding.UTF8.GetBytes(canonicalIp);
        byte[] mac = HMACSHA256.HashData(_key, data);
        return Convert.ToHexString(mac).ToLowerInvariant();
    }

    internal static string CanonicalIp(EndPoint remote)
    {
        if (remote is not IPEndPoint ip)
            throw new InvalidOperationException($"security_client_ip_not_ip: remote={remote}");
        IPAddress address = ip.Address;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => $"v4:{address}",
            AddressFamily.InterNetworkV6 => $"v6:{address}",
            _ => throw new InvalidOperationException(
                $"security_client_ip_unsupported_family: family={address.AddressFamily.ToString()}"),
        };
    }
}
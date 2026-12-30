using System.Security.Cryptography;
using System.Text;

namespace Fineage.Accounts;

public sealed record DeviceTokenGrant(string DeviceId, string Token, DateTimeOffset ExpiresAtUtc);

public enum DeviceTokenRotateStatus
{
    Ok,
    Invalid,
    Expired,
    Revoked,
    ReplayRevoked,
}

/// <summary>Result of a read-only web device token check (no rotation, no writes).</summary>
public enum DeviceTokenValidateStatus
{
    Valid,
    Invalid,
}

/// <summary>
/// Opaque device remember-me tokens. Only an HMAC-SHA256 digest is stored; the plaintext token is shown once per rotation.
/// </summary>
public sealed class DeviceTokenHasher
{
    readonly byte[] _key;

    public DeviceTokenHasher(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < DeviceTokenConfiguration.MinHashKeyBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(key),
                key.Length,
                $"Device token hash key must be at least {DeviceTokenConfiguration.MinHashKeyBytes} bytes.");
        }

        _key = key.ToArray();
    }

    public static DeviceTokenHasher LoadRequiredFromEnvironment() => new(DeviceTokenConfiguration.ReadRequiredHashKeyBytes());

    public const int TokenByteLength = 32;

    public static string IssueToken() => Base64Url(RandomNumberGenerator.GetBytes(TokenByteLength));

    public byte[] HashToken(string token)
    {
        if (string.IsNullOrEmpty(token))
            throw new ArgumentException("device token is required", nameof(token));
        byte[] bytes;
        try
        {
            bytes = Base64UrlDecode(token);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("device token is not valid base64url", nameof(token), ex);
        }

        if (bytes.Length != TokenByteLength)
            throw new ArgumentException($"device token must decode to {TokenByteLength} bytes", nameof(token));
        return HMACSHA256.HashData(_key, bytes);
    }

    public static bool HashEquals(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        if (left.Length != right.Length)
            return false;
        return CryptographicOperations.FixedTimeEquals(left, right);
    }

    internal static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] Base64UrlDecode(string text)
    {
        string s = text.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }

        return Convert.FromBase64String(s);
    }
}

public static class DeviceTokenIds
{
    public const int MinDeviceIdLength = 8;
    public const int MaxDeviceIdLength = 128;
    public const int MaxDeviceNameLength = 128;

    public static string? ValidateDeviceId(string? raw, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrWhiteSpace(raw))
            return "invalid_device_id";
        string trimmed = raw.Trim();
        if (trimmed.Length is < MinDeviceIdLength or > MaxDeviceIdLength)
            return "invalid_device_id";
        foreach (char c in trimmed)
        {
            if (c < 32 || c > 126)
                return "invalid_device_id";
        }

        canonical = trimmed;
        return null;
    }

    public static string? ValidateDeviceName(string? raw, out string? canonical)
    {
        canonical = null;
        if (raw == null)
            return null;
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        string trimmed = raw.Trim();
        if (trimmed.Length > MaxDeviceNameLength)
            return "invalid_device_name";
        foreach (char c in trimmed)
        {
            if (c < 32)
                return "invalid_device_name";
        }

        canonical = trimmed;
        return null;
    }
}
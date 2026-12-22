using System.Globalization;
using System.Security.Cryptography;

namespace Fineage.Accounts.Security;

/// <summary>
/// Fail-closed configuration for the security event log (SEC-11). Missing or invalid values throw with the variable name.
/// </summary>
public static class SecurityEventConfiguration
{
    public const string IpKeyVariable = "FINEAGE_SECURITY_LOG_IP_KEY";

    public const int MinIpKeyBytes = 32;

    /// <summary>Reads and validates the keyed IP hash secret from <see cref="IpKeyVariable"/>.</summary>
    public static byte[] ReadRequiredIpKeyBytes()
    {
        string? text = Environment.GetEnvironmentVariable(IpKeyVariable);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException(
                $"Missing required environment variable {IpKeyVariable} for security event client IP hashing.");
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(text.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException(
                $"{IpKeyVariable} must be base64-encoded key material (at least {MinIpKeyBytes} bytes).",
                ex);
        }

        if (key.Length < MinIpKeyBytes)
        {
            throw new InvalidOperationException(
                $"{IpKeyVariable} must decode to at least {MinIpKeyBytes} bytes; got {key.Length.ToString(CultureInfo.InvariantCulture)}.");
        }

        return key;
    }

    /// <summary>Validates configuration without retaining key material (startup probe).</summary>
    public static void EnsureConfigured() => _ = ReadRequiredIpKeyBytes();
}
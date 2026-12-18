using System.Globalization;
using System.Security.Cryptography;

namespace Fineage.Accounts;

/// <summary>
/// Fail-closed configuration for long-lived device remember-me tokens (SEC-14).
/// Missing or invalid values throw with the variable name.
/// </summary>
public static class DeviceTokenConfiguration
{
    public const string HashKeyVariable = "FINEAGE_DEVICE_TOKEN_HASH_KEY";
    public const string TtlDaysVariable = "FINEAGE_DEVICE_TOKEN_TTL_DAYS";

    public const int MinHashKeyBytes = 32;
    public const int MinTtlDays = 1;
    public const int MaxTtlDays = 365;

    public static byte[] ReadRequiredHashKeyBytes()
    {
        string? text = Environment.GetEnvironmentVariable(HashKeyVariable);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException(
                $"Missing required environment variable {HashKeyVariable} for device token hashing.");
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(text.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException(
                $"{HashKeyVariable} must be base64-encoded key material (at least {MinHashKeyBytes} bytes).",
                ex);
        }

        if (key.Length < MinHashKeyBytes)
        {
            throw new InvalidOperationException(
                $"{HashKeyVariable} must decode to at least {MinHashKeyBytes} bytes; got {key.Length.ToString(CultureInfo.InvariantCulture)}.");
        }

        return key;
    }

    public static TimeSpan ReadRequiredTtl()
    {
        string? text = Environment.GetEnvironmentVariable(TtlDaysVariable);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException(
                $"Missing required environment variable {TtlDaysVariable} for device token lifetime.");
        }

        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int days)
            || days is < MinTtlDays or > MaxTtlDays)
        {
            throw new InvalidOperationException(
                $"{TtlDaysVariable} must be an integer from {MinTtlDays.ToString(CultureInfo.InvariantCulture)} to {MaxTtlDays.ToString(CultureInfo.InvariantCulture)}.");
        }

        return TimeSpan.FromDays(days);
    }

    public static void EnsureConfigured()
    {
        _ = ReadRequiredHashKeyBytes();
        _ = ReadRequiredTtl();
    }
}
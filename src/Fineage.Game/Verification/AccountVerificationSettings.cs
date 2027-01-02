using System.Globalization;

namespace Fineage.Game.Verification;

/// <summary>
/// Opt-in account verification enforcement. Default off so dev, QA bots, and existing tests stay unaffected until Telegram verification is enabled.
/// </summary>
public static class AccountVerificationSettings
{
    public const string RequireVerificationVariable = "FINEAGE_REQUIRE_ACCOUNT_VERIFICATION";
    public const string PhoneHashKeyVariable = "FINEAGE_PHONE_HASH_KEY";

    public const int TrialMaxLevel = 10;
    public const long TrialMaxPlaytimeSeconds = 36_000;

    public const int MinPhoneHashKeyBytes = 32;
    public const int PhoneSaltBytes = 16;

    public static bool RequireVerification =>
        ParseBool(Environment.GetEnvironmentVariable(RequireVerificationVariable));

    public static byte[] ReadRequiredPhoneHashKeyBytes()
    {
        string? text = Environment.GetEnvironmentVariable(PhoneHashKeyVariable);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException(
                $"Missing required environment variable {PhoneHashKeyVariable} for phone verification hashing.");
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(text.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException(
                $"{PhoneHashKeyVariable} must be base64-encoded key material (at least {MinPhoneHashKeyBytes} bytes).",
                ex);
        }

        if (key.Length < MinPhoneHashKeyBytes)
        {
            throw new InvalidOperationException(
                $"{PhoneHashKeyVariable} must decode to at least {MinPhoneHashKeyBytes} bytes; got {key.Length.ToString(CultureInfo.InvariantCulture)}.");
        }

        return key;
    }

    static bool ParseBool(string? raw) =>
        !string.IsNullOrWhiteSpace(raw)
        && (string.Equals(raw.Trim(), "1", StringComparison.Ordinal)
            || string.Equals(raw.Trim(), "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw.Trim(), "on", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw.Trim(), "yes", StringComparison.OrdinalIgnoreCase));
}
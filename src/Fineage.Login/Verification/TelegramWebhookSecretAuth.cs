using System.Security.Cryptography;
using System.Text;
using Fineage.Game.Verification;

namespace Fineage.Login.Verification;

public static class TelegramWebhookSecretAuth
{
    public static bool TryValidate(string? secretHeader, string? configuredSecret, out string failure)
    {
        failure = "";
        if (string.IsNullOrWhiteSpace(configuredSecret))
        {
            failure = "webhook_disabled";
            return false;
        }

        if (string.IsNullOrWhiteSpace(secretHeader))
        {
            failure = "missing_secret";
            return false;
        }

        string provided = secretHeader.Trim();
        byte[] expected = Encoding.UTF8.GetBytes(configuredSecret);
        byte[] actual = Encoding.UTF8.GetBytes(provided);
        if (expected.Length != actual.Length
            || !CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            failure = "invalid_secret";
            return false;
        }

        return true;
    }

    public static string? ReadConfiguredSecret() => TelegramVerificationSettings.ReadWebhookSecret();
}
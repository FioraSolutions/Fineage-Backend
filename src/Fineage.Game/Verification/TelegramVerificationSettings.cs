namespace Fineage.Game.Verification;

/// <summary>
/// Opt-in Telegram bot verification on Login HTTP. Unset variables keep local dev and tests unaffected.
/// </summary>
public static class TelegramVerificationSettings
{
    public const string BotTokenVariable = "FINEAGE_TELEGRAM_BOT_TOKEN";
    public const string BotUsernameVariable = "FINEAGE_TELEGRAM_BOT_USERNAME";
    public const string WebhookSecretVariable = "FINEAGE_TELEGRAM_WEBHOOK_SECRET";

    public const int MinWebhookSecretLength = 16;
    public static readonly TimeSpan LinkTokenTtl = TimeSpan.FromMinutes(10);

    public static bool PlayerApiEnabled =>
        !string.IsNullOrWhiteSpace(BotUsername())
        && TryReadPhoneHashKey(out _);

    public static bool WebhookEnabled =>
        !string.IsNullOrWhiteSpace(ReadWebhookSecret())
        && !string.IsNullOrWhiteSpace(BotToken())
        && TryReadPhoneHashKey(out _);

    public static string? BotToken() => NormalizeToken(ReadRaw(BotTokenVariable));

    public static string? BotUsername()
    {
        string? raw = ReadRaw(BotUsernameVariable);
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        raw = raw.Trim().TrimStart('@');
        return raw.Length == 0 ? null : raw;
    }

    public static string? ReadWebhookSecret()
    {
        string? secret = ReadRaw(WebhookSecretVariable);
        if (string.IsNullOrWhiteSpace(secret))
            return null;
        secret = secret.Trim();
        return secret.Length >= MinWebhookSecretLength ? secret : null;
    }

    public static bool TryReadPhoneHashKey(out byte[] key)
    {
        try
        {
            key = AccountVerificationSettings.ReadRequiredPhoneHashKeyBytes();
            return true;
        }
        catch (InvalidOperationException)
        {
            key = [];
            return false;
        }
    }

    static string? ReadRaw(string name) => Environment.GetEnvironmentVariable(name);

    static string? NormalizeToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        raw = raw.Trim();
        return raw.Length == 0 ? null : raw;
    }

    public static string DescribeMisconfiguration()
    {
        var parts = new List<string>(4);
        if (BotUsername() == null)
            parts.Add(BotUsernameVariable);
        if (BotToken() == null)
            parts.Add(BotTokenVariable);
        if (!TryReadPhoneHashKey(out _))
            parts.Add(AccountVerificationSettings.PhoneHashKeyVariable);
        if (parts.Count == 0)
            return "verification_disabled";
        return "verification_misconfigured:"
            + string.Join(',', parts);
    }
}
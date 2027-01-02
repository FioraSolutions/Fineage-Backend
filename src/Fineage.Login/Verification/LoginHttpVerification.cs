using System.Text;
using Fineage.Accounts;
using Fineage.Game.Punishment;
using Fineage.Game.Verification;

namespace Fineage.Login.Verification;

public sealed class LoginHttpVerification
{
    public LoginHttpVerification(
        AccountVerificationLinkTokens linkTokens,
        PhoneVerificationHasher phoneHasher,
        ITelegramBotClient? telegram,
        TelegramVerificationHandler? webhook,
        string botUsername,
        string? webhookSecret)
    {
        LinkTokens = linkTokens;
        PhoneHasher = phoneHasher;
        Telegram = telegram;
        Webhook = webhook;
        BotUsername = botUsername;
        WebhookSecret = webhookSecret;
    }

    public AccountVerificationLinkTokens LinkTokens { get; }
    public PhoneVerificationHasher PhoneHasher { get; }
    public ITelegramBotClient? Telegram { get; }
    public TelegramVerificationHandler? Webhook { get; }
    public string BotUsername { get; }
    public string? WebhookSecret { get; }

    public bool PlayerApiEnabled => !string.IsNullOrEmpty(BotUsername);
    public bool WebhookEnabled => Webhook != null && !string.IsNullOrEmpty(WebhookSecret);

    public static LoginHttpVerification? TryFromEnvironment(
        IAccountStore store,
        AccountBanGate bans,
        TimeProvider time)
    {
        string? username = TelegramVerificationSettings.BotUsername();
        if (username == null || !TelegramVerificationSettings.TryReadPhoneHashKey(out byte[] pepper))
            return null;

        var phoneHasher = new PhoneVerificationHasher(pepper);
        string? webhookSecret = TelegramVerificationSettings.ReadWebhookSecret();
        byte[] linkPepper = webhookSecret != null
            ? Encoding.UTF8.GetBytes(webhookSecret)
            : pepper;
        var linkTokens = new AccountVerificationLinkTokens(linkPepper, time);

        string? botToken = TelegramVerificationSettings.BotToken();
        ITelegramBotClient? telegram = null;
        TelegramVerificationHandler? handler = null;
        if (botToken != null && webhookSecret != null)
        {
            telegram = new HttpTelegramBotClient(new HttpClient(), botToken);
            handler = new TelegramVerificationHandler(store, bans, linkTokens, phoneHasher, telegram, time);
        }

        return new LoginHttpVerification(linkTokens, phoneHasher, telegram, handler, username, webhookSecret);
    }
}
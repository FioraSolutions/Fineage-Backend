using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game.Punishment;
using Fineage.Game.Verification;
using Fineage.Login;
using Fineage.Login.Verification;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class AccountVerificationHttpTests : IDisposable
{
    readonly string? _priorPhoneKey;
    readonly string? _priorBotUser;
    readonly string? _priorWebhook;
    readonly string? _priorBotToken;
    readonly byte[] _pepper = RandomNumberGenerator.GetBytes(32);
    const string WebhookSecret = "test-webhook-secret-32chars!!";
    const string BotUsername = "FineageVerifyBot";

    public AccountVerificationHttpTests()
    {
        _priorPhoneKey = Environment.GetEnvironmentVariable(AccountVerificationSettings.PhoneHashKeyVariable);
        _priorBotUser = Environment.GetEnvironmentVariable(TelegramVerificationSettings.BotUsernameVariable);
        _priorWebhook = Environment.GetEnvironmentVariable(TelegramVerificationSettings.WebhookSecretVariable);
        _priorBotToken = Environment.GetEnvironmentVariable(TelegramVerificationSettings.BotTokenVariable);
        Environment.SetEnvironmentVariable(
            AccountVerificationSettings.PhoneHashKeyVariable,
            Convert.ToBase64String(_pepper));
        Environment.SetEnvironmentVariable(TelegramVerificationSettings.BotUsernameVariable, BotUsername);
        Environment.SetEnvironmentVariable(TelegramVerificationSettings.WebhookSecretVariable, WebhookSecret);
        Environment.SetEnvironmentVariable(TelegramVerificationSettings.BotTokenVariable, "123456:ABC-DEF");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(AccountVerificationSettings.PhoneHashKeyVariable, _priorPhoneKey);
        Environment.SetEnvironmentVariable(TelegramVerificationSettings.BotUsernameVariable, _priorBotUser);
        Environment.SetEnvironmentVariable(TelegramVerificationSettings.WebhookSecretVariable, _priorWebhook);
        Environment.SetEnvironmentVariable(TelegramVerificationSettings.BotTokenVariable, _priorBotToken);
    }

    [Fact]
    public async Task Verification_status_does_not_expose_telegram_or_phone_hash()
    {
        await using var host = await StartHost();
        var auth = await WebLogin(host.Client, "statususr");
        byte[] phone = [9, 8, 7];
        Assert.True(host.Store.TrySetAccountVerification("statususr", 424242, phone, [1], DateTimeOffset.UtcNow, false));
        using var response = await AuthedGet(host.Client, auth, "/api/account/verification/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("424242", json);
        Assert.DoesNotContain(Convert.ToBase64String(phone), json);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("verified").GetBoolean());
    }

    [Fact]
    public async Task Verification_start_returns_deep_link_and_status()
    {
        await using var host = await StartHost();
        var auth = await WebLogin(host.Client, "linkusr");
        using var response = await AuthedPost(host.Client, auth, "/api/account/verification/start", new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        string deepLink = doc.RootElement.GetProperty("telegramDeepLink").GetString()!;
        Assert.StartsWith($"https://t.me/{BotUsername}?start=verify_", deepLink, StringComparison.Ordinal);
        Assert.False(doc.RootElement.GetProperty("verified").GetBoolean());
    }

    [Fact]
    public async Task Webhook_rejects_missing_or_wrong_secret()
    {
        await using var host = await StartHost();
        using var missing = await host.Client.PostAsync(
            "/api/webhooks/telegram/verify",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/telegram/verify");
        request.Headers.TryAddWithoutValidation("X-Telegram-Bot-Api-Secret-Token", "wrong-secret-value!!!!!!");
        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var wrong = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        using var ok = await PostWebhook(host.Client, "{}");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Start_verify_token_then_contact_marks_account_verified_without_storing_raw_phone()
    {
        await using var host = await StartHost();
        const string account = "verifyme";
        var auth = await WebLogin(host.Client, account);
        using var start = await AuthedPost(host.Client, auth, "/api/account/verification/start", new { });
        using var startDoc = JsonDocument.Parse(await start.Content.ReadAsStringAsync());
        string deepLink = startDoc.RootElement.GetProperty("telegramDeepLink").GetString()!;
        string token = deepLink[(deepLink.IndexOf("start=", StringComparison.Ordinal) + "start=".Length)..];

        using (var startWebhook = await PostWebhook(host.Client, StartMessage(9001, 9001, token)))
            Assert.Equal(HttpStatusCode.OK, startWebhook.StatusCode);
        Assert.Contains(host.Telegram.Sent, m => m.ContactRequest);

        using (var contactWebhook = await PostWebhook(host.Client, ContactMessage(9001, 9001, 9001, "+1 555 010 9999")))
            Assert.Equal(HttpStatusCode.OK, contactWebhook.StatusCode);

        AccountVerificationState state = host.Store.GetAccountVerificationState(account);
        Assert.NotNull(state.Verification.VerifiedAt);
        Assert.False(state.Verification.ReverifyRequired);
        Assert.Equal(9001L, state.Verification.TelegramUserId);
        Assert.NotNull(state.Verification.PhoneHash);
        foreach (RecordingTelegramBotClient.SentMessage msg in host.Telegram.Sent)
            Assert.DoesNotContain("555", msg.Text);
    }

    [Fact]
    public async Task Reused_and_expired_tokens_are_rejected()
    {
        await using var host = await StartHost();
        var auth = await WebLogin(host.Client, "reuseusr");
        string token = host.Verification.LinkTokens.Issue("reuseusr", TimeSpan.FromMinutes(10));
        using (await PostWebhook(host.Client, StartMessage(1, 1, token)))
        { }

        host.Telegram.Sent.Clear();
        using var reused = await PostWebhook(host.Client, StartMessage(1, 1, token));
        Assert.Equal(HttpStatusCode.OK, reused.StatusCode);
        Assert.Contains("already used", host.Telegram.Sent[0].Text, StringComparison.OrdinalIgnoreCase);

        string expired = host.Verification.LinkTokens.Issue("reuseusr", TimeSpan.FromMilliseconds(1));
        await Task.Delay(15);
        host.Telegram.Sent.Clear();
        using (await PostWebhook(host.Client, StartMessage(2, 2, expired)))
        { }
        Assert.Contains("expired", host.Telegram.Sent[0].Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Forwarded_contact_with_mismatched_user_id_is_rejected()
    {
        await using var host = await StartHost();
        string token = host.Verification.LinkTokens.Issue("spoofusr", TimeSpan.FromMinutes(10));
        using (await PostWebhook(host.Client, StartMessage(500, 500, token)))
        { }

        using (await PostWebhook(host.Client, ContactMessage(500, 500, 501, "+15550101111")))
        { }
        Assert.Contains("forwarded", host.Telegram.Sent[^1].Text, StringComparison.OrdinalIgnoreCase);
        Assert.False(host.Store.GetAccountVerificationState("spoofusr").Verification.IsEffectivelyVerified);
    }

    [Fact]
    public async Task Banned_telegram_identity_is_rejected()
    {
        await using var host = await StartHost();
        const string banned = "banned-tg";
        Assert.Equal(AddAccountStatus.Created, host.Store.TryAddAccount(banned, "h", "s", 1, null));
        Assert.True(host.Store.TrySetAccountVerification(banned, 7777, [1, 2], [1], DateTimeOffset.UtcNow, false));
        WriteBan(host.Store, banned);

        string token = host.Verification.LinkTokens.Issue("freshusr", TimeSpan.FromMinutes(10));
        using (await PostWebhook(host.Client, StartMessage(7777, 7777, token)))
        { }
        Assert.Contains("identity cannot", host.Telegram.Sent[^1].Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Banned_phone_hash_is_rejected_on_contact()
    {
        await using var host = await StartHost();
        const string banned = "phone-ban";
        Assert.Equal(AddAccountStatus.Created, host.Store.TryAddAccount(banned, "h", "s", 1, null));
        var hasher = new PhoneVerificationHasher(_pepper);
        byte[] salt = PhoneVerificationHasher.CreateSalt();
        byte[] hash = hasher.HashNormalizedPhone("+15559998888", salt);
        Assert.True(host.Store.TrySetAccountVerification(banned, 8888, hash, salt, DateTimeOffset.UtcNow, false));
        WriteBan(host.Store, banned);
        Assert.True(
            host.Store.TryGetAccountByNormalizedPhone("+15559998888", hasher, out string owner)
            && string.Equals(owner, banned, StringComparison.OrdinalIgnoreCase));

        const string applicant = "phoneapplicant";
        await WebLogin(host.Client, applicant);
        string token = host.Verification.LinkTokens.Issue(applicant, TimeSpan.FromMinutes(10));
        using (await PostWebhook(host.Client, StartMessage(9002, 9002, token)))
        { }
        using (await PostWebhook(host.Client, ContactMessage(9002, 9002, 9002, "+15559998888")))
        { }
        Assert.Contains("identity cannot", host.Telegram.Sent[^1].Text, StringComparison.OrdinalIgnoreCase);
        Assert.False(host.Store.GetAccountVerificationState("phoneapplicant").Verification.IsEffectivelyVerified);
    }

    [Fact]
    public async Task Reverify_required_clears_after_successful_contact()
    {
        await using var host = await StartHost();
        const string account = "reverifyusr";
        await WebLogin(host.Client, account);
        byte[] salt = PhoneVerificationHasher.CreateSalt();
        var hasher = new PhoneVerificationHasher(_pepper);
        byte[] hash = hasher.HashNormalizedPhone("+15551234567", salt);
        Assert.True(host.Store.TrySetAccountVerification(account, 6000, hash, salt, DateTimeOffset.UtcNow.AddDays(-1), true));

        string token = host.Verification.LinkTokens.Issue(account, TimeSpan.FromMinutes(10));
        using (await PostWebhook(host.Client, StartMessage(6000, 6000, token)))
        { }
        using (await PostWebhook(host.Client, ContactMessage(6000, 6000, 6000, "+15551234567")))
        { }

        AccountVerificationSnapshot verification = host.Store.GetAccountVerificationState(account).Verification;
        Assert.True(verification.IsEffectivelyVerified);
        Assert.False(verification.ReverifyRequired);
    }

    static void WriteBan(IAccountStore store, string account)
    {
        var snapshot = new PunishmentSnapshot
        {
            Rows =
            [
                new PunishmentRow
                {
                    Key = account,
                    Affect = PunishmentAffect.Account,
                    Type = PunishmentType.Ban,
                    Reason = "test ban",
                },
            ],
        };
        store.CommitEconomy([], [], [
            new WorldStateDocument(
                PunishmentStateJson.System,
                PunishmentStateJson.SchemaVersion,
                2,
                JsonSerializer.Serialize(snapshot, PunishmentStateJson.Options)),
        ]);
    }

    static string StartMessage(long userId, long chatId, string token) =>
        $$"""
        {
          "update_id": 1,
          "message": {
            "message_id": 1,
            "from": { "id": {{userId}} },
            "chat": { "id": {{chatId}} },
            "text": "/start {{token}}"
          }
        }
        """;

    static string ContactMessage(long userId, long chatId, long contactUserId, string phone) =>
        $$"""
        {
          "update_id": 2,
          "message": {
            "message_id": 2,
            "from": { "id": {{userId}} },
            "chat": { "id": {{chatId}} },
            "contact": { "user_id": {{contactUserId}}, "phone_number": "{{phone}}" }
          }
        }
        """;

    static async Task<HttpResponseMessage> PostWebhook(HttpClient client, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/telegram/verify");
        request.Headers.TryAddWithoutValidation("X-Telegram-Bot-Api-Secret-Token", WebhookSecret);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return await client.SendAsync(request);
    }

    async Task<VerificationHost> StartHost()
    {
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var telegram = new RecordingTelegramBotClient();
        var verification = BuildVerification(store, WorldStatePunishments.Gate(store), telegram);
        var http = await LoginHttpHost.StartAsync(
            service,
            System.Net.IPAddress.Loopback,
            0,
            LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]),
            TimeProvider.System,
            accountVerification: verification);
        var client = new HttpClient { BaseAddress = new Uri(http.BaseUrl + "/") };
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Origin",
            new Uri(http.BaseUrl).GetLeftPart(UriPartial.Authority));
        return new VerificationHost(http, store, verification, telegram, client);
    }

    LoginHttpVerification BuildVerification(IAccountStore store, AccountBanGate bans, ITelegramBotClient telegram)
    {
        var phoneHasher = new PhoneVerificationHasher(_pepper);
        var linkTokens = new AccountVerificationLinkTokens(TimeProvider.System, WebhookSecret);
        var handler = new TelegramVerificationHandler(store, bans, linkTokens, phoneHasher, telegram, TimeProvider.System);
        return new LoginHttpVerification(linkTokens, phoneHasher, telegram, handler, BotUsername, WebhookSecret);
    }

    static async Task<WebAuth> WebLogin(HttpClient client, string username)
    {
        await Register(client, username);
        using var response = await client.PostAsync(
            "/api/auth/login",
            Json(new { username, password = "securepass123", deviceId = $"dev-{username}", scope = "web" }));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return new WebAuth(
            doc.RootElement.GetProperty("deviceToken").GetString()!,
            $"dev-{username}");
    }

    static async Task Register(HttpClient client, string username) =>
        await client.PostAsync(
            "/api/auth/register",
            Json(new { username, password = "securepass123" }));

    static async Task<HttpResponseMessage> AuthedGet(HttpClient client, WebAuth auth, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        request.Headers.TryAddWithoutValidation("X-Fineage-Device-Id", auth.DeviceId);
        return await client.SendAsync(request);
    }

    static async Task<HttpResponseMessage> AuthedPost(HttpClient client, WebAuth auth, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        request.Headers.TryAddWithoutValidation("X-Fineage-Device-Id", auth.DeviceId);
        request.Content = Json(body);
        return await client.SendAsync(request);
    }

    static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    sealed record WebAuth(string Token, string DeviceId);

    sealed class VerificationHost(
        LoginHttpHost http,
        IAccountStore store,
        LoginHttpVerification verification,
        RecordingTelegramBotClient telegram,
        HttpClient client) : IAsyncDisposable
    {
        public LoginHttpHost Http { get; } = http;
        public IAccountStore Store { get; } = store;
        public LoginHttpVerification Verification { get; } = verification;
        public RecordingTelegramBotClient Telegram { get; } = telegram;
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Http.DisposeAsync();
        }
    }

    sealed class RecordingTelegramBotClient : ITelegramBotClient
    {
        public List<SentMessage> Sent { get; } = [];

        public Task SendContactRequestAsync(long chatId, string text, CancellationToken cancellationToken = default)
        {
            Sent.Add(new SentMessage(chatId, text, ContactRequest: true));
            return Task.CompletedTask;
        }

        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken = default)
        {
            Sent.Add(new SentMessage(chatId, text, ContactRequest: false));
            return Task.CompletedTask;
        }

        public sealed record SentMessage(long ChatId, string Text, bool ContactRequest);
    }
}
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game.Punishment;
using Fineage.Login;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Login.Tests;

public class WebDeviceTokenScopeTests
{
    [Fact]
    public async Task Web_token_is_refused_by_game_device_login_renewal()
    {
        await using var host = await StartHost();
        using var client = Client(host.Host);

        await Register(client, "scope_user", "securepass123");
        var web = await Login(client, new
        {
            username = "scope_user",
            password = "securepass123",
            deviceId = "browser-web",
            scope = "web"
        });
        string webToken = web.Body.GetProperty("deviceToken").GetString()!;

        var gameRenew = await Login(client, new
        {
            username = "scope_user",
            deviceId = "browser-web",
            deviceToken = webToken
        });
        Assert.Equal(HttpStatusCode.Unauthorized, gameRenew.Status);
        Assert.Equal(
            DeviceTokenValidator.UnauthorizedErrorCode,
            gameRenew.Body.GetProperty("error").GetString());
    }

    [Fact]
    public void Game_token_is_refused_by_DeviceTokenValidator()
    {
        var store = MemoryAccountStore.InMemory();
        var service = LoginServiceForStore(store);
        service.Register("valid01", "secretsecret1");
        var issued = service.LoginLandingPasswordAsync(
                "valid01",
                "secretsecret1",
                "game-device",
                null,
                DeviceTokenScope.Game,
                Loopback,
                default)
            .GetAwaiter().GetResult();
        string token = issued.Value!.RememberDevice!.Token;

        DeviceTokenValidator.Result auth = service.WebTokenValidator.AuthenticateWeb(
            $"Bearer {token}",
            "game-device",
            claimedAccount: null);
        Assert.Equal(DeviceTokenValidator.Outcome.Unauthorized, auth.Kind);
    }

    [Fact]
    public async Task Two_web_browsers_and_one_game_client_stay_logged_in()
    {
        await using var host = await StartHost();
        using var client = Client(host.Host);

        await Register(client, "multi01", "securepass123");
        var game = await Login(client, new
        {
            username = "multi01",
            password = "securepass123",
            deviceId = "game-client"
        });
        var webA = await Login(client, new
        {
            username = "multi01",
            password = "securepass123",
            deviceId = "browser-a",
            scope = "web"
        });
        var webB = await Login(client, new
        {
            username = "multi01",
            password = "securepass123",
            deviceId = "browser-b",
            scope = "web"
        });

        Assert.Equal("game", game.Body.GetProperty("tokenScope").GetString());
        Assert.Equal("web", webA.Body.GetProperty("tokenScope").GetString());
        Assert.Equal("web", webB.Body.GetProperty("tokenScope").GetString());

        string gameToken = game.Body.GetProperty("deviceToken").GetString()!;
        var rotated = await Login(client, new
        {
            username = "multi01",
            deviceId = "game-client",
            deviceToken = gameToken
        });
        Assert.Equal(HttpStatusCode.OK, rotated.Status);

        var service = host.Service;
        Assert.Equal(
            DeviceTokenValidator.Outcome.Authorized,
            service.WebTokenValidator.AuthenticateWeb(
                Bearer(webA.Body.GetProperty("deviceToken").GetString()),
                "browser-a",
                null).Kind);
        Assert.Equal(
            DeviceTokenValidator.Outcome.Authorized,
            service.WebTokenValidator.AuthenticateWeb(
                Bearer(webB.Body.GetProperty("deviceToken").GetString()),
                "browser-b",
                null).Kind);
    }

    [Fact]
    public async Task Web_logout_revokes_token_immediately()
    {
        await using var host = await StartHost();
        using var client = Client(host.Host);

        await Register(client, "logout1", "securepass123");
        var web = await Login(client, new
        {
            username = "logout1",
            password = "securepass123",
            deviceId = "browser-logout",
            scope = "web"
        });
        string token = web.Body.GetProperty("deviceToken").GetString()!;

        var logout = await WebLogout(client, token, "browser-logout");
        Assert.Equal(HttpStatusCode.OK, logout.Status);

        Assert.Equal(
            DeviceTokenValidator.Outcome.Unauthorized,
            host.Service.WebTokenValidator.AuthenticateWeb(Bearer(token), "browser-logout", null).Kind);

        var again = await WebLogout(client, token, "browser-logout");
        Assert.Equal(HttpStatusCode.Unauthorized, again.Status);
        AssertUnauthorizedBody(again.Body);
    }

    [Fact]
    public async Task Valid_web_token_wrong_account_or_device_returns_same_generic_401()
    {
        await using var host = await StartHost();
        using var client = Client(host.Host);

        await Register(client, "owner01", "securepass123");
        await Register(client, "other01", "securepass123");
        var web = await Login(client, new
        {
            username = "owner01",
            password = "securepass123",
            deviceId = "browser-owner",
            scope = "web"
        });
        string token = web.Body.GetProperty("deviceToken").GetString()!;

        var wrongAccount = await WebLogout(client, token, "browser-owner", claimedAccount: "other01");
        var wrongDevice = await WebLogout(client, token, "browser-wrong", claimedAccount: "owner01");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongAccount.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongDevice.Status);
        AssertUnauthorizedBody(wrongAccount.Body);
        AssertUnauthorizedBody(wrongDevice.Body);
        Assert.Equal(
            wrongAccount.Body.GetProperty("error").GetString(),
            wrongDevice.Body.GetProperty("error").GetString());
    }

    [Fact]
    public void Read_only_validation_writes_no_rows_and_parallel_validations_succeed()
    {
        var store = MemoryAccountStore.InMemory();
        var deps = LoginServiceDependencies.Create(TimeProvider.System);
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            deps);
        service.Register("rouserr1", "secretsecret1");
        var issued = service.LoginLandingPasswordAsync(
                "rouserr1",
                "secretsecret1",
                "ro-device",
                null,
                DeviceTokenScope.Web,
                Loopback,
                default)
            .GetAwaiter().GetResult();
        string token = issued.Value!.RememberDevice!.Token;
        byte[] hash = deps.DeviceTokens.Hasher.HashToken(token);
        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        Assert.Equal(
            DeviceTokenValidateStatus.Valid,
            store.TryValidateWebDeviceToken("ro-device", hash, now, out string accountBefore));
        Assert.Equal("rouserr1", accountBefore);

        Parallel.For(0, 8, _ =>
        {
            DeviceTokenValidator.Result auth = service.WebTokenValidator.AuthenticateWeb(
                Bearer(token),
                "ro-device",
                null);
            Assert.Equal(DeviceTokenValidator.Outcome.Authorized, auth.Kind);
        });

        Assert.Equal(
            DeviceTokenValidateStatus.Valid,
            store.TryValidateWebDeviceToken("ro-device", hash, now, out string accountAfter));
        Assert.Equal(accountBefore, accountAfter);
    }

    [Fact]
    public void Banned_account_gets_403_from_validator_and_logout_still_revokes_token()
    {
        var now = new DateTimeOffset(2025, 9, 1, 12, 0, 0, TimeSpan.Zero);
        var store = MemoryAccountStore.InMemory();
        var deps = LoginServiceDependencies.Create(new FixedTimeProvider(now));
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            deps);
        service.Register("bannedweb", "secretsecret1");
        var issued = service.LoginLandingPasswordAsync(
                "bannedweb",
                "secretsecret1",
                "ban-device",
                null,
                DeviceTokenScope.Web,
                Loopback,
                default)
            .GetAwaiter().GetResult();
        string token = issued.Value!.RememberDevice!.Token;

        long punishmentRevision = 1;
        WriteBan(store, "bannedweb", "Login suspended", ref punishmentRevision);

        DeviceTokenValidator.Result banned = service.WebTokenValidator.AuthenticateWeb(Bearer(token), "ban-device", null);
        Assert.Equal(DeviceTokenValidator.Outcome.Banned, banned.Kind);

        LoginResult<bool> logout = service.WebLogout(Bearer(token), "ban-device", null);
        Assert.True(logout.Ok);

        Assert.Equal(
            DeviceTokenValidator.Outcome.Unauthorized,
            service.WebTokenValidator.AuthenticateWeb(Bearer(token), "ban-device", null).Kind);
    }

    [Fact]
    public void Web_token_is_refused_at_exact_24_hour_expiry_boundary()
    {
        var issuedAt = new DateTimeOffset(2025, 7, 10, 8, 0, 0, TimeSpan.Zero);
        var expiresAt = issuedAt.Add(DeviceTokenScopeRules.WebTokenLifetime);
        var store = MemoryAccountStore.InMemory();
        var deps = LoginServiceDependencies.Create(new FixedTimeProvider(issuedAt));
        var hasher = deps.DeviceTokens.Hasher;
        (string pwHash, string salt, int iterations) = PasswordHasher.Hash("secretsecret1");
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("ttlbound", pwHash, salt, iterations, null));
        string plain = DeviceTokenHasher.IssueToken();
        byte[] hash = hasher.HashToken(plain);
        Assert.True(store.UpsertDeviceToken("ttlbound", "ttl-device", null, hash, issuedAt, expiresAt, DeviceTokenScope.Web));

        var justBefore = new DeviceTokenValidator(
            store,
            hasher,
            WorldStatePunishments.Gate(store),
            new FixedTimeProvider(expiresAt.AddTicks(-1)));
        Assert.Equal(
            DeviceTokenValidator.Outcome.Authorized,
            justBefore.AuthenticateWeb($"Bearer {plain}", "ttl-device", null).Kind);

        var atExpiry = new DeviceTokenValidator(
            store,
            hasher,
            WorldStatePunishments.Gate(store),
            new FixedTimeProvider(expiresAt));
        Assert.Equal(
            DeviceTokenValidator.Outcome.Unauthorized,
            atExpiry.AuthenticateWeb($"Bearer {plain}", "ttl-device", null).Kind);
    }

    [Fact]
    public async Task Web_logout_without_allowed_origin_is_refused()
    {
        await using var host = await StartHost();
        using var withOrigin = Client(host.Host);

        await Register(withOrigin, "origusr1", "securepass123");
        var web = await Login(withOrigin, new
        {
            username = "origusr1",
            password = "securepass123",
            deviceId = "origin-device",
            scope = "web"
        });
        string token = web.Body.GetProperty("deviceToken").GetString()!;

        using var bare = new HttpClient { BaseAddress = new Uri(host.Host.BaseUrl + "/") };
        var noOrigin = await WebLogoutOnClient(bare, token, "origin-device");
        Assert.Equal(HttpStatusCode.Forbidden, noOrigin.Status);
        Assert.Equal("origin_not_allowed", noOrigin.Body.GetProperty("error").GetString());

        using var evil = new HttpClient { BaseAddress = new Uri(host.Host.BaseUrl + "/") };
        var badOrigin = await WebLogoutOnClient(evil, token, "origin-device", origin: "http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, badOrigin.Status);
        Assert.Equal("origin_not_allowed", badOrigin.Body.GetProperty("error").GetString());
    }

    [Fact]
    public void Web_login_token_never_appears_in_JSON_errors_or_scrubbed_logs()
    {
        var store = MemoryAccountStore.InMemory();
        var service = LoginServiceForStore(store);
        service.Register("leak01", "secretsecret1");
        var issued = service.LoginLandingPasswordAsync(
                "leak01",
                "secretsecret1",
                "leak-device",
                null,
                DeviceTokenScope.Web,
                Loopback,
                default)
            .GetAwaiter().GetResult();
        string token = issued.Value!.RememberDevice!.Token;

        DeviceTokenValidator.Result fail = service.WebTokenValidator.AuthenticateWeb(
            Bearer(token),
            "wrong-device",
            null);
        Assert.Equal(DeviceTokenValidator.Outcome.Unauthorized, fail.Kind);

        string logLine = $"probe token={token}";
        string scrubbed = FineageLogging.Scrub(logLine);
        Assert.DoesNotContain(token, scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain(token, store.ExportSnapshot(), StringComparison.Ordinal);
    }

    [Fact]
    public void Password_rehash_revokes_web_device_tokens()
    {
        var store = MemoryAccountStore.InMemory();
        var service = LoginServiceForStore(store);
        service.Register("webpwuser", "secretsecret1");
        var issued = service.LoginLandingPasswordAsync(
                "webpwuser",
                "secretsecret1",
                "web-pw-device",
                null,
                DeviceTokenScope.Web,
                Loopback,
                default)
            .GetAwaiter().GetResult();
        string token = issued.Value!.RememberDevice!.Token;

        Assert.True(store.TryGetCredential("webpwuser", out var cred));
        (string hash, string salt, int iterations) = PasswordHasher.Hash("secretsecret1");
        Assert.True(store.TryUpdateAccountPassword(cred.AccountName, hash, salt, iterations));

        Assert.Equal(
            DeviceTokenValidator.Outcome.Unauthorized,
            service.WebTokenValidator.AuthenticateWeb(Bearer(token), "web-pw-device", null).Kind);
    }

    [Fact]
    public async Task Web_login_uses_24_hour_token_lifetime()
    {
        var now = new DateTimeOffset(2025, 8, 1, 12, 0, 0, TimeSpan.Zero);
        var store = MemoryAccountStore.InMemory();
        var deps = LoginServiceDependencies.Create(new FixedTimeProvider(now));
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            deps);
        service.Register("ttlwebusr", "secretsecret1");
        var issued = await service.LoginLandingPasswordAsync(
            "ttlwebusr",
            "secretsecret1",
            "ttl-device",
            null,
            DeviceTokenScope.Web,
            Loopback);
        Assert.True(issued.Ok);
        Assert.NotNull(issued.Value?.RememberDevice);
        DateTimeOffset expires = issued.Value.RememberDevice.ExpiresAtUtc;
        Assert.Equal(now.Add(DeviceTokenScopeRules.WebTokenLifetime), expires);
    }

    static void AssertUnauthorizedBody(JsonElement body)
    {
        Assert.False(body.GetProperty("ok").GetBoolean());
        Assert.Equal(DeviceTokenValidator.UnauthorizedErrorCode, body.GetProperty("error").GetString());
    }

    static string Bearer(string? token) => $"Bearer {token}";

    static async Task Register(HttpClient client, string username, string password) =>
        await Post(client, "/api/auth/register", new { username, password });

    static async Task<AuthCall> Login(HttpClient client, object body) =>
        await Post(client, "/api/auth/login", body);

    static async Task<AuthCall> WebLogout(
        HttpClient client,
        string token,
        string deviceId,
        string? claimedAccount = null) =>
        await WebLogoutOnClient(client, token, deviceId, claimedAccount, origin: null);

    static async Task<AuthCall> WebLogoutOnClient(
        HttpClient client,
        string token,
        string deviceId,
        string? claimedAccount = null,
        string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/web/logout");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("X-Fineage-Device-Id", deviceId);
        if (claimedAccount != null)
            request.Headers.TryAddWithoutValidation("X-Fineage-Account", claimedAccount);
        if (origin != null)
            request.Headers.TryAddWithoutValidation("Origin", origin);
        using var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        return new AuthCall(response.StatusCode, doc.RootElement.Clone());
    }

    static void WriteBan(MemoryAccountStore store, string account, string reason, ref long revision)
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
                    Reason = reason,
                },
            ],
        };
        store.CommitEconomy([], [], [new WorldStateDocument(
            PunishmentStateJson.System,
            PunishmentStateJson.SchemaVersion,
            ++revision,
            JsonSerializer.Serialize(snapshot, PunishmentStateJson.Options))]);
    }

    static readonly IPEndPoint Loopback = new(IPAddress.Loopback, 0);

    async Task<TestHost> StartHost()
    {
        var store = MemoryAccountStore.InMemory();
        var service = LoginServiceForStore(store);
        var host = await LoginHttpHost.StartAsync(
            service,
            IPAddress.Loopback,
            0,
            LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]),
            TimeProvider.System);
        return new TestHost(host, store, service);
    }

    static LoginService LoginServiceForStore(MemoryAccountStore store) =>
        new(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));

    static HttpClient Client(LoginHttpHost host)
    {
        var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl + "/") };
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Origin",
            new Uri(host.BaseUrl).GetLeftPart(UriPartial.Authority));
        return client;
    }

    static async Task<AuthCall> Post(HttpClient client, string path, object body)
    {
        string json = JsonSerializer.Serialize(body);
        using var response = await client.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));
        string text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        return new AuthCall(response.StatusCode, doc.RootElement.Clone());
    }

    sealed class TestHost(LoginHttpHost host, MemoryAccountStore store, LoginService service) : IAsyncDisposable
    {
        public LoginHttpHost Host { get; } = host;
        public MemoryAccountStore Store { get; } = store;
        public LoginService Service { get; } = service;

        public async ValueTask DisposeAsync() => await Host.DisposeAsync();
    }

    sealed record AuthCall(HttpStatusCode Status, JsonElement Body);

    sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
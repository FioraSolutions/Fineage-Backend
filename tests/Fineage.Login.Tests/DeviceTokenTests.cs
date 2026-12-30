using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Login;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Login.Tests;

public class DeviceTokenTests
{
    [Fact]
    public async Task Password_login_with_deviceId_issues_token_and_never_persists_plaintext()
    {
        await using var host = await StartHost();
        using var client = Client(host.Host);
        var store = host.Store;

        await Post(client, "/api/auth/register", new { username = "dev_user", password = "securepass123" });

        var login = await Post(client, "/api/auth/login", new
        {
            username = "dev_user",
            password = "securepass123",
            deviceId = "workstation-01",
            deviceName = "MacBook"
        });
        Assert.Equal(HttpStatusCode.OK, login.Status);
        string? token = login.Body.GetProperty("deviceToken").GetString();
        string? expires = login.Body.GetProperty("expiresAtUtc").GetString();
        Assert.False(string.IsNullOrEmpty(token));
        Assert.False(string.IsNullOrEmpty(expires));
        Assert.Equal("workstation-01", login.Body.GetProperty("deviceId").GetString());

        string snapshot = store.ExportSnapshot();
        Assert.DoesNotContain(token, snapshot, StringComparison.Ordinal);

    }

    [Fact]
    public async Task Device_login_rotates_token_and_old_token_replay_revokes_device()
    {
        await using var host = await StartHost();
        using var client = Client(host.Host);

        await Post(client, "/api/auth/register", new { username = "rotate_me", password = "securepass123" });
        var first = await Post(client, "/api/auth/login", new
        {
            username = "rotate_me",
            password = "securepass123",
            deviceId = "phone-aaa"
        });
        string original = first.Body.GetProperty("deviceToken").GetString()!;

        var second = await Post(client, "/api/auth/login", new
        {
            username = "rotate_me",
            deviceId = "phone-aaa",
            deviceToken = original
        });
        Assert.Equal(HttpStatusCode.OK, second.Status);
        string rotated = second.Body.GetProperty("deviceToken").GetString()!;
        Assert.NotEqual(original, rotated);

        var replay = await Post(client, "/api/auth/login", new
        {
            username = "rotate_me",
            deviceId = "phone-aaa",
            deviceToken = original
        });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.Status);
        Assert.Equal("invalid_credentials", replay.Body.GetProperty("error").GetString());

        var afterRevoke = await Post(client, "/api/auth/login", new
        {
            username = "rotate_me",
            deviceId = "phone-aaa",
            deviceToken = rotated
        });
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.Status);
    }

    [Fact]
    public async Task Revoke_one_device_and_revoke_all()
    {
        await using var host = await StartHost();
        using var client = Client(host.Host);

        await Post(client, "/api/auth/register", new { username = "revoker", password = "securepass123" });
        var a = await Post(client, "/api/auth/login", new
        {
            username = "revoker",
            password = "securepass123",
            deviceId = "device-a"
        });
        var b = await Post(client, "/api/auth/login", new
        {
            username = "revoker",
            password = "securepass123",
            deviceId = "device-b"
        });

        var revokeOne = await Post(client, "/api/auth/device/revoke", new
        {
            username = "revoker",
            password = "securepass123",
            deviceId = "device-a"
        });
        Assert.Equal(HttpStatusCode.OK, revokeOne.Status);

        var useA = await Post(client, "/api/auth/login", new
        {
            username = "revoker",
            deviceId = "device-a",
            deviceToken = a.Body.GetProperty("deviceToken").GetString()
        });
        Assert.Equal(HttpStatusCode.Unauthorized, useA.Status);

        var useB = await Post(client, "/api/auth/login", new
        {
            username = "revoker",
            deviceId = "device-b",
            deviceToken = b.Body.GetProperty("deviceToken").GetString()
        });
        Assert.Equal(HttpStatusCode.OK, useB.Status);

        var revokeAll = await Post(client, "/api/auth/device/revoke-all", new
        {
            username = "revoker",
            password = "securepass123"
        });
        Assert.Equal(HttpStatusCode.OK, revokeAll.Status);
        Assert.Equal(1, revokeAll.Body.GetProperty("revoked").GetInt32());
    }

    [Fact]
    public async Task Expired_device_token_is_rejected()
    {
        var now = new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var store = MemoryAccountStore.InMemory();
        var hasher = new DeviceTokenHasher(Convert.FromBase64String(Environment.GetEnvironmentVariable(DeviceTokenConfiguration.HashKeyVariable)!));
        var policy = new DeviceTokenPolicy(hasher, TimeSpan.FromDays(30));
        var deps = new LoginServiceDependencies(
            new AuthThrottlePolicy(AuthThrottleSettings.Standard, new FixedTimeProvider(now)),
            new KdfBudget(KdfBudgetSettings.Standard),
            new FixedTimeProvider(now),
            policy);
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            deps);
        service.Register("expuser1", "secretsecret1");
        var issued = service.LoginLandingPasswordAsync(
                "expuser1", "secretsecret1", "exp-device", null, DeviceTokenScope.Game, Loopback, default)
            .GetAwaiter().GetResult();
        Assert.True(issued.Ok);
        string token = issued.Value!.RememberDevice!.Token;

        DateTimeOffset later = now.AddDays(31);
        deps = new LoginServiceDependencies(
            new AuthThrottlePolicy(AuthThrottleSettings.Standard, new FixedTimeProvider(later)),
            new KdfBudget(KdfBudgetSettings.Standard),
            new FixedTimeProvider(later),
            policy);
        service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), deps);
        var login = await service.LoginLandingDeviceTokenAsync("expuser1", "exp-device", token, Loopback);
        Assert.False(login.Ok);
        Assert.Equal("device_token_expired", login.Code);
    }

    [Fact]
    public void Password_rehash_revokes_all_device_tokens()
    {
        var store = MemoryAccountStore.InMemory();
        var service = LoginServiceForStore(store);
        service.Register("pwuser01", "secretsecret1");
        var issued = service.LoginLandingPasswordAsync(
                "pwuser01", "secretsecret1", "pw-device", null, DeviceTokenScope.Game, Loopback, default)
            .GetAwaiter().GetResult();
        string token = issued.Value!.RememberDevice!.Token;

        Assert.True(store.TryGetCredential("pwuser01", out var cred));
        (string hash, string salt, int iterations) = PasswordHasher.Hash("secretsecret1");
        Assert.True(store.TryUpdateAccountPassword(cred.AccountName, hash, salt, iterations));

        var after = service.LoginLandingDeviceTokenAsync("pwuser01", "pw-device", token, Loopback).GetAwaiter().GetResult();
        Assert.False(after.Ok);
        Assert.Equal("invalid_credentials", after.Code);
    }

    [Fact]
    public void Security_logs_and_store_snapshot_scrub_device_token_values()
    {
        var store = MemoryAccountStore.InMemory();
        var service = LoginServiceForStore(store);
        service.Register("loguser1", "secretsecret1");
        var issued = service.LoginLandingPasswordAsync(
                "loguser1", "secretsecret1", "log-device", null, DeviceTokenScope.Game, Loopback, default)
            .GetAwaiter().GetResult();
        string token = issued.Value!.RememberDevice!.Token;

        string logLine = $"token={token} password=ignored";
        string scrubbed = FineageLogging.Scrub(logLine);
        Assert.DoesNotContain(token, scrubbed, StringComparison.Ordinal);

        string json = store.ExportSnapshot();
        Assert.DoesNotContain(token, json, StringComparison.Ordinal);
    }

    static LoginService LoginServiceForStore(MemoryAccountStore store) =>
        new(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));

    static readonly IPEndPoint Loopback = new(IPAddress.Loopback, 0);

    async Task<TestHost> StartHost()
    {
        var store = MemoryAccountStore.InMemory();
        var hasher = new DeviceTokenHasher(Convert.FromBase64String(
            Environment.GetEnvironmentVariable(DeviceTokenConfiguration.HashKeyVariable)!));
        var host = await LoginHttpHost.StartAsync(
            new LoginService(
                store,
                new ZoneTicketStore(store, ZoneIdentity.Resolve()),
                WorldStatePunishments.Gate(store),
                LoginServiceDependencies.Create(TimeProvider.System)),
            IPAddress.Loopback,
            0,
            LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]),
            TimeProvider.System);
        return new TestHost(host, store, hasher);
    }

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

    sealed class TestHost(LoginHttpHost host, MemoryAccountStore store, DeviceTokenHasher hasher) : IAsyncDisposable
    {
        public LoginHttpHost Host { get; } = host;
        public MemoryAccountStore Store { get; } = store;
        public DeviceTokenHasher Hasher { get; } = hasher;

        public async ValueTask DisposeAsync() => await Host.DisposeAsync();
    }

    sealed record AuthCall(HttpStatusCode Status, JsonElement Body);

    sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
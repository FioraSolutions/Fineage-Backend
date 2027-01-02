using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game.Admin;
using Fineage.Game.AntiBot;
using Fineage.Game;
using Fineage.Game.Punishment;
using Fineage.Zone;
using Fineage.Zone.Admin;
using Fineage.Zone.Security;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AntiBotAdminHttpTests : IDisposable
{
    readonly string? _priorToken;
    readonly CancellationTokenSource _shutdown = new();
    const string Token = "test-admin-token-abcdefghijklmnop";

    public AntiBotAdminHttpTests()
    {
        _priorToken = Environment.GetEnvironmentVariable(AdminHttpBearerAuth.AdminTokenVariable);
        Environment.SetEnvironmentVariable(AdminHttpBearerAuth.AdminTokenVariable, Token);
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        _shutdown.Dispose();
        Environment.SetEnvironmentVariable(AdminHttpBearerAuth.AdminTokenVariable, _priorToken);
    }

    [Fact]
    public async Task Admin_http_rejects_missing_token_and_lists_flagged_rows()
    {
        await using var host = await StartHostAsync();
        using var client = host.Client;

        using var denied = await client.GetAsync("/api/admin/antibot/flagged");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var ok = await Authorized(client).GetAsync("/api/admin/antibot/flagged?minScore=10&limit=10");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        using var doc = JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.NotEmpty(doc.RootElement.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Economy_freeze_toggle_blocks_trade_refusal_path()
    {
        await using var host = await StartHostAsync();
        const string account = "freezeacct";
        Assert.Equal(AddAccountStatus.Created, host.Bench.Store.TryAddAccount(account, "h", "s", 1, null));
        using var freeze = await Authorized(host.Client).PostAsync(
            $"/api/admin/antibot/{account}/freeze-economy",
            Json(new { frozen = true }));
        Assert.Equal(HttpStatusCode.OK, freeze.StatusCode);
        AccountVerificationState state = host.Bench.Store.GetAccountVerificationState(account);
        Assert.True(state.Verification.EconomyFrozen);
    }

    [Fact]
    public async Task Challenge_sets_reverify_and_cascade_ban_links_accounts()
    {
        await using var host = await StartHostAsync();
        const string seed = "cascade-seed";
        const string twin = "cascade-twin";
        Assert.Equal(AddAccountStatus.Created, host.Bench.Store.TryAddAccount(seed, "h", "s", 1, null));
        Assert.Equal(AddAccountStatus.Created, host.Bench.Store.TryAddAccount(twin, "h2", "s2", 1, null));
        byte[] phone = [1, 3, 5];
        Assert.True(host.Bench.Store.TrySetAccountVerification(seed, 55, phone, [1], DateTimeOffset.UtcNow, false));
        Assert.True(host.Bench.Store.TrySetAccountVerification(twin, 55, phone, [2], DateTimeOffset.UtcNow, false));

        using var challenge = await Authorized(host.Client).PostAsync(
            $"/api/admin/antibot/{seed}/challenge",
            new StringContent("", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, challenge.StatusCode);
        Assert.True(host.Bench.Store.GetAccountVerificationState(seed).Verification.ReverifyRequired);

        using var ban = await Authorized(host.Client).PostAsync(
            $"/api/admin/antibot/{seed}/ban-cascade",
            new StringContent("", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, ban.StatusCode);
        using var banDoc = JsonDocument.Parse(await ban.Content.ReadAsStringAsync());
        var banned = banDoc.RootElement.GetProperty("bannedAccounts").EnumerateArray().Select(e => e.GetString()).ToHashSet();
        Assert.Contains(seed, banned);
        Assert.Contains(twin, banned);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.True(host.Bench.World.PunishmentManager.IsBanned(AccountLoginNames.Require(seed), 0, now));
        Assert.True(host.Bench.World.PunishmentManager.IsBanned(AccountLoginNames.Require(twin), 0, now));
    }

    static HttpClient Authorized(HttpClient client)
    {
        var clone = new HttpClient { BaseAddress = client.BaseAddress };
        clone.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        return clone;
    }

    static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    async Task<TestHost> StartHostAsync()
    {
        var hub = new BotSuspicionTelemetryHub();
        var store = MemoryAccountStore.InMemory();
        var bench = new WorldBench(LoadTestCombatSettings.Disabled, store: store);
        bench.World.UseBotSuspicionTelemetry(hub);
        bench.World.StartSimulation(_shutdown.Token);

        long t = 1_000_000;
        var session = new ZoneSession();
        session.Bind(42001, "botacct", "BotHero", classId: 0);
        session.ClientIpKey = "v4:10.9.0.1";
        session.ClientSubnetKey = "v4net:10.9.0.0";
        bench.World.RunOnWorldThread(() =>
        {
            hub.OnSessionEnter(new BotSuspicionSessionContext(
                session.ObjectId, session.Account, session.ClientIpKey, session.ClientSubnetKey), t);
            for (int i = 0; i < 20; i++)
            {
                t += 1100;
                hub.RecordAction(new BotSuspicionSessionContext(
                    session.ObjectId, session.Account, session.ClientIpKey, session.ClientSubnetKey),
                    BotSuspicionActionKind.Attack,
                    t);
            }
        });

        var auth = new ZoneAdminHttpAuth(Token, ZoneTestAdminPolicy.DefaultWorldGate, webTokens: null);
        ZoneAdminHttpHost? http = await ZoneAdminHttpHost.TryStartAsync(
            bench.World,
            auth,
            NoopLoginSessionKicker.Instance,
            System.Net.IPAddress.Loopback,
            0,
            CancellationToken.None);
        Assert.NotNull(http);
        var client = new HttpClient { BaseAddress = new Uri(http!.BaseUrl) };
        return new TestHost(bench, http, client);
    }

    sealed class TestHost(WorldBench bench, ZoneAdminHttpHost http, HttpClient client) : IAsyncDisposable
    {
        public WorldBench Bench { get; } = bench;
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await http.DisposeAsync();
            Bench.Dispose();
        }
    }
}
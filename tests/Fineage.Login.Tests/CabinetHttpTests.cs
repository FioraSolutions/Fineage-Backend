using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game.Punishment;
using Fineage.Login;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class CabinetHttpTests
{
    [Fact]
    public async Task Cabinet_characters_requires_valid_web_token()
    {
        await using var host = await StartHost();
        using var client = Client(host.Host);

        await Register(client, "cabusr01", "securepass123");
        var web = await Login(client, new
        {
            username = "cabusr01",
            password = "securepass123",
            deviceId = "cab-browser",
            scope = "web"
        });
        string token = web.Body.GetProperty("deviceToken").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/cabinet/characters");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("X-Fineage-Device-Id", "cab-browser");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var bad = new HttpRequestMessage(HttpMethod.Get, "/api/cabinet/characters");
        bad.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid");
        bad.Headers.TryAddWithoutValidation("X-Fineage-Device-Id", "cab-browser");
        using var unauthorized = await client.SendAsync(bad);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    static async Task Register(HttpClient client, string username, string password) =>
        await Post(client, "/api/auth/register", new { username, password });

    static async Task<AuthCall> Login(HttpClient client, object body) =>
        await Post(client, "/api/auth/login", body);

    static async Task<AuthCall> Post(HttpClient client, string path, object body)
    {
        string json = JsonSerializer.Serialize(body);
        using var response = await client.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));
        string text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        return new AuthCall(response.StatusCode, doc.RootElement.Clone());
    }

    static readonly System.Net.IPEndPoint Loopback = new(System.Net.IPAddress.Loopback, 0);

    async Task<TestHost> StartHost()
    {
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var host = await LoginHttpHost.StartAsync(
            service,
            System.Net.IPAddress.Loopback,
            0,
            LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]),
            TimeProvider.System);
        return new TestHost(host, service);
    }

    static HttpClient Client(LoginHttpHost host)
    {
        var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl + "/") };
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Origin",
            new Uri(host.BaseUrl).GetLeftPart(UriPartial.Authority));
        return client;
    }

    sealed class TestHost(LoginHttpHost host, LoginService service) : IAsyncDisposable
    {
        public LoginHttpHost Host { get; } = host;
        public LoginService Service { get; } = service;

        public async ValueTask DisposeAsync() => await Host.DisposeAsync();
    }

    sealed record AuthCall(HttpStatusCode Status, JsonElement Body);
}
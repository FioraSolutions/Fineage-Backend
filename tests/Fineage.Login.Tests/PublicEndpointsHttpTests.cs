using System.Net;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Punishment;
using Fineage.Login;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class PublicEndpointsHttpTests
{
    [Fact]
    public async Task Public_endpoints_returns_fineage_world_defaults()
    {
        await using var host = await LoginHttpHost.StartAsync(
            new LoginService(
                MemoryAccountStore.InMemory(),
                new ZoneTicketStore(MemoryAccountStore.InMemory(), ZoneIdentity.Resolve()),
                WorldStatePunishments.Gate(MemoryAccountStore.InMemory()),
                LoginServiceDependencies.Create(TimeProvider.System)),
            System.Net.IPAddress.Loopback,
            0,
            LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]),
            TimeProvider.System);

        using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl + "/") };
        using var response = await client.GetAsync("/api/public/endpoints");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("https://fineage.world", doc.RootElement.GetProperty("websiteOrigin").GetString());
        Assert.Equal("https://api.fineage.world", doc.RootElement.GetProperty("apiOrigin").GetString());
        Assert.Equal("https://dl.fineage.world", doc.RootElement.GetProperty("downloadBaseUrl").GetString());
        Assert.Equal("https://fineage.world/account", doc.RootElement.GetProperty("accountPageUrl").GetString());
        Assert.Equal(FineagePublicEndpoints.PrimaryLoginNetHost, doc.RootElement.GetProperty("loginNetHost").GetString());
        Assert.Equal("127.0.0.1", doc.RootElement.GetProperty("gameNetHost").GetString());
        Assert.Equal(".fineage.world", doc.RootElement.GetProperty("cookieDomain").GetString());
        Assert.Equal(".evpoint.by", doc.RootElement.GetProperty("cookieDomainLegacy").GetString());
    }
}
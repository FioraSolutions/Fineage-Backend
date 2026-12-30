using System.Net;
using System.Net.Http;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Protocol.Health;
using Fineage.Testing.Postgres;
using Npgsql;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Login.Tests;

/// <summary>#989: Login liveness vs readiness.</summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class LoginHealthTests
{
    [Fact]
    public async Task Readiness_is_503_and_status_not_ok_while_the_database_check_fails()
    {
        bool databaseUp = false;
        var board = new HealthBoard();
        board.AddReadyProbe("database", () => new HealthCheck("database", databaseUp, databaseUp ? "reachable" : "no connection within 3s"));
        var store = MemoryAccountStore.InMemory();
        await using var host = await LoginHttpHost.StartAsync(
            new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System)),
            IPAddress.Loopback,
            0,
            LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]),
            TimeProvider.System,
            zoneStatus: UnavailableZoneStatus.Instance,
            health: board);
        using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl + "/") };

        using (var live = await client.GetAsync("/health/live"))
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        using (var ready = await client.GetAsync("/health/ready"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
            using var doc = JsonDocument.Parse(await ready.Content.ReadAsStringAsync());
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            var database = doc.RootElement.GetProperty("checks").EnumerateArray().Single(check => check.GetProperty("name").GetString() == "database");
            Assert.Contains("no connection", database.GetProperty("detail").GetString());
        }

        using (var status = await client.GetAsync("/api/status"))
        {
            Assert.Equal(HttpStatusCode.OK, status.StatusCode);
            using var doc = JsonDocument.Parse(await status.Content.ReadAsStringAsync());
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("login").GetBoolean());
            Assert.False(doc.RootElement.GetProperty("database").GetBoolean());
        }

        databaseUp = true;
        using (var ready = await client.GetAsync("/health/ready"))
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public void Database_probe_names_an_unreachable_database()
    {
        // Port 1 on loopback refuses at once: the probe must fail with the reason, never pass or hang.
        string ca = Path.Combine(Path.GetTempPath(), "fineage-health-ca-" + Guid.NewGuid().ToString("n") + ".crt");
        File.WriteAllText(ca, "-----BEGIN CERTIFICATE-----\ntest\n-----END CERTIFICATE-----\n");
        using var dataSource = PostgresConnectionStrings.CreateDataSource(
            "Host=127.0.0.1;Port=1;Username=x;Password=x;Database=x;Timeout=2;SSL Mode=VerifyFull;Root Certificate=" + ca);
        var check = PostgresAccountStore.CheckDatabase(dataSource, MigrationRunner.CreateDefault(), TimeSpan.FromSeconds(3));
        Assert.False(check.Ok);
        Assert.Equal("database", check.Name);
        Assert.False(string.IsNullOrWhiteSpace(check.Detail));
    }

    [Fact]
    public void Memory_store_readiness_has_no_external_database()
    {
        var report = Cli.LoginHealth(MemoryAccountStore.InMemory()).Readiness();
        Assert.True(report.Ok);
        Assert.Contains(report.Checks, check => check.Name == "database" && check.Ok);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Migrated_postgres_is_ready()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        var check = store.CheckDatabase(TimeSpan.FromSeconds(5));
        Assert.True(check.Ok, check.Detail);
        Assert.True(Cli.LoginHealth(store).Readiness().Ok);
    }
}

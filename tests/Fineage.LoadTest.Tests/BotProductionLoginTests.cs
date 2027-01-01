using System.Net;
using System.Net.Sockets;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.Login;
using Fineage.Login.Net;
using Fineage.Net.Host;
using Fineage.Testing;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.LoadTest.Tests;

/// <summary>Retail QA path: accounts pre-registered; Net auth never uses RegisterIfMissing.</summary>
public sealed class BotProductionLoginTests
{
    const string Account = "qaretail01";
    const string Password = HandoffTestSecrets.LoadTestPassword;

    [Fact]
    public async Task Preregistered_account_logs_in_without_register_if_missing()
    {
        await using var login = await LoginHarness.StartAsync();
        var stats = new BotStats { BotId = 0, Account = Account };
        var scenario = Scenario(login.Port);
        scenario.BotProfiles[0] = new QaBotSpawnProfile
        {
            Account = Account,
            Password = Password,
            ClassId = 0,
            CharacterName = "QaRetail"
        };
        await using var bot = new FineageBotClient(scenario, 0, stats, new BotPeerDirectory())
        {
            PlaintextTransport = true
        };

        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            bot.ConnectAndEnterAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));

        // Handoff targets a closed zone port: failure at zone_connect proves login, roster, and character select completed.
        Assert.Equal("zone_connect", stats.EntryPhase);
        Assert.True(ex is SocketException or InvalidOperationException, ex.ToString());
    }

    [Fact]
    public async Task Unknown_account_fails_when_register_if_missing_disabled()
    {
        await using var login = await LoginHarness.StartAsync(registerAccount: false);
        var stats = new BotStats { BotId = 0, Account = "missing_account" };
        await using var bot = new FineageBotClient(Scenario(login.Port), 0, stats, new BotPeerDirectory())
        {
            PlaintextTransport = true
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            bot.ConnectAndEnterAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("auth rejected", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    static LoadScenario Scenario(int loginPort) => new()
    {
        Name = "bot-production-login",
        BotCount = 1,
        AccountPrefix = "unused",
        Password = Password,
        RegisterIfMissing = false,
        NetClientName = "fineage-qabot",
        LoginHost = IPAddress.Loopback.ToString(),
        LoginPort = loginPort,
        GatekeeperTravelShare = 0
    };

    sealed class LoginHarness : IAsyncDisposable
    {
        readonly TcpListener _listener;
        readonly CancellationTokenSource _cts = new();
        Task _serve = Task.CompletedTask;

        LoginHarness(TcpListener listener, int port)
        {
            _listener = listener;
            Port = port;
        }

        public int Port { get; }

        public static async Task<LoginHarness> StartAsync(bool registerAccount = true)
        {
            var store = MemoryAccountStore.InMemory();
            string zoneId = Guid.NewGuid().ToString("N");
            var tokens = new ZoneTicketStore(store, zoneId);
            var service = new LoginService(
                store,
                tokens,
                WorldStatePunishments.Gate(store),
                LoginServiceDependencies.Create(TimeProvider.System),
                create: new CharacterCreateOptions());
            if (registerAccount)
                Assert.True(service.Register(Account, Password).Ok);

            int zonePort = UnusedPort();
            var server = new NetLoginServer(service, TimeProvider.System, zonePort: zonePort);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var harness = new LoginHarness(listener, port);
            harness._serve = Task.Run(() => harness.ServeAsync(server), CancellationToken.None);
            return harness;
        }

        async Task ServeAsync(NetLoginServer server)
        {
            try
            {
                using TcpClient accepted = await _listener.AcceptTcpClientAsync(_cts.Token);
                await using var serverSession = NetServerTestPeer.Open(
                    accepted,
                    settings: TcpConnectionAdmissionSettings.HighConnectionFanout,
                    endpoint: "qa-login",
                    inboxCapacity: 256,
                    outboundCapacity: NetConnection.DefaultOutboundCapacity);
                Task read = serverSession.RunReadLoopAsync();
                try
                {
                    await server.HandleAsync(serverSession.Connection, serverSession.Token);
                }
                finally
                {
                    await serverSession.CancelSessionAsync();
                    try { await read; } catch { /* shutdown */ }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync();
            _listener.Stop();
            try { await _serve.WaitAsync(TimeSpan.FromSeconds(2)); } catch { /* shutdown */ }
            _cts.Dispose();
        }

        static int UnusedPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Net.Host;
using Fineage.Zone.Interest;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;

namespace Fineage.Zone;

/// <summary>
/// Loopback zone listener for the selftest and tests on the Net (PacketEnvelope) transport.
/// </summary>
sealed class ZoneHost : IAsyncDisposable
{
    readonly CancellationTokenSource _cts;
    readonly Action _stop;

    ZoneHost(CancellationTokenSource cts, int port, Action stop)
    {
        _cts = cts;
        Port = port;
        _stop = stop;
    }

    public int Port { get; }

    /// <summary>
    /// Net listener on an ephemeral port, with the world simulation started beside it.
    /// Geo is explicitly empty: the selftest asserts the exact destination it asked for, and
    /// <see cref="GeoEngine.LoadDefault"/> would silently pick up an operator's local
    /// <c>data/geodata</c> and clip the leg, so the same test passed in CI (no region files)
    /// and failed on a dev box with them installed. Keep this host geo-free; geo behavior is
    /// covered by the dedicated geo tests.
    /// </summary>
    public static ZoneHost StartNet(HandoffTokens tokens, ZoneWorld? world = null, IAccountStore? accounts = null)
    {
        var cts = new CancellationTokenSource();
        // Loopback selftest only: Cedric 5-gremlin hall. Program.cs always hosts the full enabled datapack.
        // Production parity defaults are explicit constants here; this host never reads the environment.
        var deployment = FineageEnvironment.Resolve();
        string? dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)
            ?? GameData.FindDataDirectory(Directory.GetCurrentDirectory());
        if (dataDir == null)
            throw new InvalidOperationException("data directory not found; cannot load admin allowlist");
        ZoneAdminPolicy adminPolicy = ZoneAdminPolicy.LoadFromEnvironment(deployment, dataDir, adminEnvText: "0");
        var created = world ?? new ZoneWorld(
            LoadTestCombatSettings.FromEnvironment(),
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy,
            aoi: new SingleCellAoi(),
            accounts: accounts,
            includeEnabledMaps: false,
            activeMapId: SpawnCatalog.SmokeMapId,
            geo: Geo.GeoEngine.Empty,
            ledgerJournal: new MemoryLedgerJournal()
);
        created.StartSimulation(cts.Token);
        TcpServerTlsCredentials netTls = TcpServerTlsCredentials.LoadFromConfiguredPaths();
        TimeSpan netTlsHandshakeDeadline = NetTcpTlsSettings.RequireHandshakeDeadline();
        var server = new NetTcpServer(
            TimeProvider.System,
            TcpConnectionAdmissionSettings.HighConnectionFanout,
            netTls,
            netTlsHandshakeDeadline);
        var netZone = new NetZoneServer(tokens, created, TimeProvider.System, accounts);
        _ = server.RunAsync(
            "127.0.0.1",
            0,
            netZone.HandleAsync,
            cts.Token,
            maxConnections: 16,
            inboxCapacity: 64,
            outboundCapacity: NetConnection.DefaultOutboundCapacity);

        int port = 0;
        for (int i = 0; i < 200 && port == 0; i++)
        {
            Thread.Sleep(10);
            port = server.BoundPort;
        }

        if (port == 0)
            throw new InvalidOperationException("zone net server did not bind a port");

        return new ZoneHost(cts, port, () => { });
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        _stop();
        _cts.Dispose();
    }
}

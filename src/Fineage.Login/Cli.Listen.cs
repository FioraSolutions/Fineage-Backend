using System.Net;
using Fineage.Game.Punishment;
using Fineage.Login.Net;
using Fineage.Net.Host;
using Fineage.Protocol.Health;
using Fineage.Protocol.Telemetry;
using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Game;
using Fineage.Game.Economy;

namespace Fineage.Login;

public static partial class Cli
{
    /// <summary>
    /// #989 Login readiness: the database answers and every migration of this build is applied (checked at most every
    /// 2 s, 3 s connect limit). An in-memory store (tests, tools) has no database to lose.
    /// </summary>
    internal static HealthBoard LoginHealth(IAccountStore accounts)
    {
        var board = new HealthBoard();
        if (accounts is PostgresAccountStore postgres)
        {
            var probe = new CachedProbe(() => postgres.CheckDatabase(TimeSpan.FromSeconds(3)), TimeSpan.FromSeconds(2));
            board.AddReadyProbe("database", probe.Read);
        }
        else
        {
            board.AddReadyProbe("database", () => new HealthCheck("database", true, $"{accounts.GetType().Name}: no external database"));
        }

        return board;
    }

    static async Task<bool> ListenAsync(
        IAccountStore? store,
        string? databaseUrl,
        IPAddress bindAddress,
        string bindDisplay,
        int httpPort,
        TextWriter output,
        TextWriter error)
    {
        IAccountStore accounts;
        try
        {
            if (store == null)
            {
                string runtimeUrl = PostgresConnectionStrings.ResolveRuntime(databaseUrl);
                PostgresConnectionStrings.EnsureProcessRole(runtimeUrl, PostgresConnectionStrings.ProcessRole.Login);
                accounts = AccountStoreFactory.Open(runtimeUrl);
            }
            else
            {
                accounts = store;
            }
        }
        catch (Exception ex)
        {
            error.WriteLine($"[LOGIN] {ex.Message}");
            return false;
        }

        try
        {
            _ = FineageEnvironment.Resolve();
            SecurityEventLog.EnsureConfigured();
            LoginLoadTestSettings.RefuseIfMisconfiguredForProduction();
        }
        catch (InvalidOperationException ex)
        {
            error.WriteLine($"[LOGIN] {ex.Message}");
            return false;
        }

        var handoff = ZoneTicketStore.ForEnvironment(accounts);

        // #996: the zone's punishments in the shared database, not a punishments.json beside the zone.
        var accountBans = WorldStatePunishments.Gate(accounts);
        EconomyLedger? ledger = null;
        LedgerTxSequence? ledgerIds = null;
        if (accounts is PostgresAccountStore postgres)
        {
            ledger = new EconomyLedger(postgres.OpenLedgerJournal(), StarterKitLedger.IdempotencyWallMilliseconds);
            ledgerIds = new LedgerTxSequence();
        }

        var service = new LoginService(
            accounts,
            handoff,
            accountBans,
            LoginServiceDependencies.Create(TimeProvider.System),
            deleteAfterDays: CharacterRules.DeleteAfterDays,
            create: CharacterCreateOptions.FromEnvironment(),
            ledger: ledger,
            ledgerIds: ledgerIds);
        LoginHttpHost? http = null;
        string host = bindAddress.Equals(IPAddress.Any) ? "0.0.0.0" : bindDisplay;
        int maxConnections = LoginNetSettings.MaxConnections;
        int outboundQueue = LoginNetSettings.OutboundQueue;
        int maxMsgPerSec = LoginNetSettings.MaxMessagesPerSecond;

        using var shutdown = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            shutdown.Cancel();
        };
        // A service manager or container stops Login with SIGTERM. Without this the runtime exits on it
        // straight away and in-flight work (HTTP, Net accept/handlers) is not given a clean stop (#993).
        using var sigterm = System.Runtime.InteropServices.PosixSignalRegistration.Create(
            System.Runtime.InteropServices.PosixSignal.SIGTERM,
            context =>
            {
                context.Cancel = true;
                shutdown.Cancel();
            });

        HttpZoneStatusSource? zoneProbe = HttpZoneStatusSource.FromEnvironment(error);
        IZoneStatusSource loginZoneStatus = zoneProbe != null ? zoneProbe : UnavailableZoneStatus.Instance;

        // Start Net TCP before HTTP so PacketEnvelope login works even if Kestrel hangs.
        // One zone endpoint for the handoff ticket, the startup log and the clients: ZoneHandoff
        // owns the FINEAGE_ZONE_PORT / FINEAGE_NET_ZONE_PORT precedence. Using NetSettings.ZonePort
        // here while the log used AdvertisePort let a stale env var advertise a dead source port.
        var netLogin = new NetLoginServer(
            service,
            TimeProvider.System,
            zoneHost: ZoneHandoff.AdvertiseHost,
            zonePort: ZoneHandoff.AdvertisePort,
            zoneStatus: loginZoneStatus);
        TcpConnectionAdmissionSettings tcpAdmission =
            LoginLoadTestSettings.AccountPrefix != null && LoginLoadTestSettings.Password != null
                ? TcpConnectionAdmissionSettings.HighConnectionFanout
                : TcpConnectionAdmissionSettings.ProductionListen;
        TcpServerTlsCredentials netTls = TcpServerTlsCredentials.LoadFromConfiguredPaths();
        TimeSpan netTlsHandshakeDeadline = NetTcpTlsSettings.RequireHandshakeDeadline();
        var netTcp = new NetTcpServer(TimeProvider.System, tcpAdmission, netTls, netTlsHandshakeDeadline) { Endpoint = "login" };
        output.WriteLine("[LOGIN] account login bans from database world_state 'punishment'");

        output.WriteLine($"[LOGIN] net listen {bindDisplay}:{NetSettings.LoginPort} (PacketEnvelope)");
        Task netTask = netTcp.RunAsync(
            host,
            NetSettings.LoginPort,
            netLogin.HandleAsync,
            shutdown.Token,
            maxConnections,
            NetSettings.InboxCapacity,
            outboundQueue);

        try
        {
            IZoneStatusSource zoneStatus = loginZoneStatus;
            var loginHealth = LoginHealth(accounts);
            // #992: /metrics exports the same liveness/readiness the HTTP host serves.
            Fineage.Protocol.Telemetry.FineageTelemetry.Health = loginHealth;
            LoginHttpSecuritySettings httpSecurity = LoginHttpSecuritySettings.ResolveForListen(httpPort);
            http = await LoginHttpHost.StartAsync(
                service,
                bindAddress,
                httpPort,
                httpSecurity,
                TimeProvider.System,
                zoneStatus: zoneStatus,
                health: loginHealth,
                loginSessions: netLogin.AccountSessions).ConfigureAwait(false);
            zoneProbe = null;
        }
        catch (Exception ex)
        {
            zoneProbe?.Dispose();
            error.WriteLine(
                $"[LOGIN] http {httpPort} failed; Login will not run without HTTP (/health/ready and play landing).");
            WriteExceptionChain(error, ex);
            shutdown.Cancel();
            try
            {
                await netTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception netEx)
            {
                error.WriteLine($"[LOGIN] net stopped after http failure: {netEx.Message}");
            }

            return false;
        }

        output.WriteLine(
            $"[LOGIN] listen net={bindDisplay}:{NetSettings.LoginPort} http={(http != null ? http.BaseUrl : "off")} store=postgres (maxConn={maxConnections} msgPerSec={maxMsgPerSec})");
        if (http != null)
        {
            output.WriteLine(http.ZoneStatusProbe == null
                ? "[LOGIN] GET /api/status (zone probe disabled)"
                : $"[LOGIN] GET /api/status (zone probe {http.ZoneStatusProbe})");
        }

        output.WriteLine($"[LOGIN] zone handoff target {ZoneHandoff.AdvertiseHost}:{ZoneHandoff.AdvertisePort}");
        if (CharacterCreateOptions.EnvironmentUsesLegacyHumanOnly())
        {
            output.WriteLine(
                "[LOGIN] ignoring Human-only FINEAGE_ALLOWED_RACES/CLASSES; all Interlude base races are creatable.");
        }

        output.WriteLine("[LOGIN] creatable classes " + FormatIds(service.CreatableClassIds));

        await using FineageMetricsHost? metrics = FineageMetricsHost.Start("login", output, error);

        if (netTask == null)
        {
            error.WriteLine("[LOGIN] nothing to serve: Net is always on, this should be unreachable");
            return false;
        }

        try
        {
            await netTask.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error.WriteLine($"listen failed on {bindDisplay}: {ex.Message}");
            return false;
        }
        finally
        {
            shutdown.Cancel();
            if (http != null)
                await http.DisposeAsync().ConfigureAwait(false);
        }

        return true;
    }

    static string FormatIds(IReadOnlySet<int> ids)
    {
        var list = new int[ids.Count];
        int n = 0;
        foreach (int id in ids)
            list[n++] = id;
        Array.Sort(list);
        return string.Join(',', list);
    }
}

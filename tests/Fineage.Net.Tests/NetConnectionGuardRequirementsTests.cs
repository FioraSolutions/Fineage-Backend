using System.Net;
using System.Net.Sockets;
using System.IO;
using Fineage.Login;
using Fineage.Login.Net;
using Fineage.Net.Host;
using Fineage.Testing;
using Fineage.Accounts;
using Xunit;

namespace Fineage.Net.Tests;

/// <summary>
/// Guards and admission settings are mandatory on server <see cref="NetConnection"/> construction.
/// </summary>
public sealed class NetConnectionGuardRequirementsTests
{
    [Fact]
    public void NetConnection_constructor_rejects_null_admission_settings()
    {
        using var preAuth = new PreAuthenticationGuard(
            CancellationToken.None,
            TcpConnectionAdmissionSettings.ProductionListen.PreAuthenticationDeadline,
            TimeProvider.System);
        (TcpClient tcp, Stream stream) = ConnectedLoopbackClient();
        using (tcp)
        using (stream)
        {
            Assert.Throws<ArgumentNullException>(() =>
                new NetConnection(tcp, stream, 8, admissionSettings: null!, preAuth));
        }
    }

    [Fact]
    public void NetConnection_constructor_rejects_null_pre_auth_guard()
    {
        (TcpClient tcp, Stream stream) = ConnectedLoopbackClient();
        using (tcp)
        using (stream)
        {
            Assert.Throws<ArgumentNullException>(() =>
                new NetConnection(
                    tcp,
                    stream,
                    8,
                    TcpConnectionAdmissionSettings.ProductionListen,
                    preAuthenticationGuard: null!));
        }
    }

    [Fact]
    public async Task Login_net_host_closes_silent_socket_at_pre_auth_deadline()
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var settings = TcpConnectionAdmissionSettings.ProductionListen;
        var server = NetTcpTestServer.Create(clock, settings, endpoint: "login");
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var lobby = new NetLoginServer(service, TimeProvider.System);
        int port = await StartLoginAsync(server, lobby, clock, cts.Token);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using var stream = await NetTcpTestServer.ConnectTlsAsync(client, cts.Token);
        await Task.Delay(50, cts.Token);
        var read = stream.ReadAsync(new byte[1], cts.Token).AsTask();
        clock.Advance(settings.PreAuthenticationDeadline + TimeSpan.FromSeconds(1));
        int bytes = await read;
        Assert.Equal(0, bytes);
    }

    static async Task<int> StartLoginAsync(
        NetTcpServer server,
        NetLoginServer lobby,
        FakeTimeProvider clock,
        CancellationToken ct)
    {
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(
            () => server.RunAsync(
                "127.0.0.1",
                0,
                lobby.HandleAsync,
                ct,
                maxConnections: 4,
                inboxCapacity: 32,
                outboundCapacity: NetConnection.DefaultOutboundCapacity),
            ct);
        for (int i = 0; i < 150; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(1));
            if (server.BoundPort > 0)
                return server.BoundPort;
            await Task.Delay(10, ct);
        }

        throw new InvalidOperationException("login net server did not bind");
    }

    static (TcpClient Client, Stream Stream) ConnectedLoopbackClient()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        client.Connect(((IPEndPoint)listener.LocalEndpoint).Address, ((IPEndPoint)listener.LocalEndpoint).Port);
        listener.AcceptTcpClient().Dispose();
        listener.Stop();
        return (client, client.GetStream());
    }
}
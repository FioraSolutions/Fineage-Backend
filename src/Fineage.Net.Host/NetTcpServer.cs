using System.Net;
using System.Net.Sockets;

namespace Fineage.Net.Host;

public sealed class NetTcpServer
{
    readonly BoundedKeyedLimiter _peerLimiter;
    readonly TcpConnectionAdmission _admission;
    readonly TimeProvider _time;

    public int BoundPort { get; private set; }

    /// <summary>Telemetry <c>endpoint</c> tag for this listener (<c>login</c> or <c>zone</c>).</summary>
    public string Endpoint { get; init; } = "net";

    public NetTcpServer()
        : this(TimeProvider.System)
    {
    }

    public NetTcpServer(TimeProvider time)
    {
        _time = time;
        _peerLimiter = new BoundedKeyedLimiter(
            TcpConnectionAdmissionSettings.KeyStoreCapacity,
            TcpConnectionAdmissionSettings.KeyEntryTimeToLive,
            time);
        _admission = TcpConnectionAdmission.CreateDefault(_peerLimiter);
    }

    internal NetTcpServer(TimeProvider time, TcpConnectionAdmission admission)
    {
        _time = time;
        _admission = admission;
        _peerLimiter = admission.Limiter;
    }

    public async Task RunAsync(
        string host,
        int port,
        Func<NetConnection, CancellationToken, Task> handler,
        CancellationToken ct,
        int maxConnections = 128,
        int inboxCapacity = 256,
        int outboundCapacity = NetConnection.DefaultOutboundCapacity)
    {
        IPAddress address = host is "0.0.0.0" or "*" or ""
            ? IPAddress.Any
            : IPAddress.Parse(host);

        var listener = new TcpListener(address, port);
        listener.Start();
        BoundPort = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var slots = new SemaphoreSlim(Math.Max(1, maxConnections));
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (!slots.Wait(0))
                {
                    NetTelemetry.ConnectionRejected(Endpoint);
                    client.Dispose();
                    continue;
                }

                TcpConnectionAdmissionLease? admitted = _admission.TryAdmit(client);
                if (admitted == null)
                {
                    NetTelemetry.ConnectionRejected(Endpoint);
                    slots.Release();
                    continue;
                }

                _ = Task.Run(async () =>
                {
                    NetTelemetry.ConnectionOpened(Endpoint);
                    using var admissionLease = admitted;
                    TcpClient liveClient = admissionLease.Client;
                    try
                    {
                        using var preAuth = new PreAuthenticationGuard(
                            ct,
                            TcpConnectionAdmissionSettings.PreAuthenticationDeadline,
                            _time);
                        using var partialAssembly = new PartialFrameAssemblyGuard(
                            preAuth.Token,
                            TcpConnectionAdmissionSettings.PartialFrameAssemblyDeadline,
                            _time);
                        using var session = CancellationTokenSource.CreateLinkedTokenSource(
                            preAuth.Token,
                            partialAssembly.Token);
                        await using var conn = new NetConnection(liveClient, inboxCapacity, Endpoint, outboundCapacity);
                        conn.BindPreAuthenticationGuard(preAuth);
                        var read = conn.RunReadLoopAsync(session.Token, partialAssembly);
                        try
                        {
                            await handler(conn, session.Token).ConfigureAwait(false);
                        }
                        finally
                        {
                            try { session.Cancel(); } catch (ObjectDisposedException) { /* ignore */ }
                            try { await read.ConfigureAwait(false); } catch { /* ignore */ }
                        }
                    }
                    catch
                    {
                        /* connection-level failures must not take down the accept loop */
                    }
                    finally
                    {
                        NetTelemetry.ConnectionClosed(Endpoint);
                        try { slots.Release(); } catch (ObjectDisposedException) { /* accept loop ended */ }
                    }
                }, CancellationToken.None);
            }
        }
        finally
        {
            listener.Stop();
        }
    }
}
using System.Net;
using System.Net.Sockets;

namespace Fineage.Net.Host;

public sealed class NetTcpServer
{
    readonly BoundedKeyedLimiter _peerLimiter;
    readonly TcpConnectionAdmission _admission;
    readonly TcpConnectionAdmissionSettings _admissionSettings;
    readonly TimeProvider _time;

    public int BoundPort { get; private set; }

    /// <summary>Telemetry <c>endpoint</c> tag for this listener (<c>login</c> or <c>zone</c>).</summary>
    public string Endpoint { get; init; } = "net";

    public NetTcpServer(TimeProvider time, TcpConnectionAdmissionSettings admissionSettings)
    {
        ArgumentNullException.ThrowIfNull(admissionSettings);
        _time = time;
        _admissionSettings = admissionSettings;
        _peerLimiter = new BoundedKeyedLimiter(
            admissionSettings.KeyStoreCapacity,
            admissionSettings.KeyEntryTimeToLive,
            time);
        _admission = new TcpConnectionAdmission(_peerLimiter, admissionSettings);
    }

    public async Task RunAsync(
        string host,
        int port,
        Func<NetConnection, CancellationToken, Task> handler,
        CancellationToken ct,
        int maxConnections,
        int inboxCapacity,
        int outboundCapacity)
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
                        await using var serverSession = NetServerSession.Open(
                            liveClient,
                            _admissionSettings,
                            _time,
                            ct,
                            inboxCapacity,
                            Endpoint,
                            outboundCapacity);
                        Task read = serverSession.RunReadLoopAsync();
                        try
                        {
                            await handler(serverSession.Connection, serverSession.Token).ConfigureAwait(false);
                        }
                        finally
                        {
                            await serverSession.CancelSessionAsync().ConfigureAwait(false);
                            try { await read.ConfigureAwait(false); } catch { /* connection shutdown */ }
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
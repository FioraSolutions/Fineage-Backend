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
        _peerLimiter = new BoundedKeyedLimiter(admissionSettings.KeyStoreCapacity);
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

        var slots = new SemaphoreSlim(Math.Max(1, maxConnections));
        var connections = new InFlightConnections();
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

                EndPoint? remote;
                try
                {
                    remote = client.Client.RemoteEndPoint;
                }
                catch (SocketException ex)
                {
                    NetTelemetry.ConnectionRejected(Endpoint);
                    NetHostLog.Information(
                        $"tcp_admission_rejected endpoint={Endpoint}: reason=remote_endpoint_unavailable error={ex.SocketErrorCode}");
                    client.Dispose();
                    slots.Release();
                    continue;
                }

                if (remote == null)
                {
                    NetTelemetry.ConnectionRejected(Endpoint);
                    NetHostLog.Error($"tcp_admission_rejected endpoint={Endpoint}: reason=remote_endpoint_missing");
                    client.Dispose();
                    slots.Release();
                    continue;
                }

                TcpConnectionAdmissionLease? admitted = _admission.TryAdmit(client, Endpoint, remote);
                if (admitted == null)
                {
                    NetTelemetry.ConnectionRejected(Endpoint);
                    slots.Release();
                    continue;
                }

                connections.Enter();
                _ = Task.Run(
                    () => ServeConnectionAsync(
                        admitted,
                        handler,
                        ct,
                        inboxCapacity,
                        outboundCapacity,
                        slots,
                        connections),
                    CancellationToken.None);
            }
        }
        finally
        {
            listener.Stop();
            await connections.WhenDrainedAsync().ConfigureAwait(false);
            slots.Dispose();
        }
    }

    async Task ServeConnectionAsync(
        TcpConnectionAdmissionLease admitted,
        Func<NetConnection, CancellationToken, Task> handler,
        CancellationToken acceptCancellation,
        int inboxCapacity,
        int outboundCapacity,
        SemaphoreSlim slots,
        InFlightConnections connections)
    {
        NetTelemetry.ConnectionOpened(Endpoint);
        using var admissionLease = admitted;
        TcpClient liveClient = admissionLease.Client;
        NetServerSession? serverSession = null;
        Task<NetReadLoopCompletion>? readLoop = null;
        try
        {
            serverSession = NetServerSession.Open(
                liveClient,
                _admissionSettings,
                _time,
                acceptCancellation,
                inboxCapacity,
                Endpoint,
                outboundCapacity);
            readLoop = serverSession.RunReadLoopAsync();
            try
            {
                await handler(serverSession.Connection, serverSession.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (serverSession.Token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                LogHandlerFailure(Endpoint, ex);
            }
        }
        catch (Exception ex)
        {
            NetHostLog.Error(
                $"connection_task_failed endpoint={Endpoint}: {ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            if (serverSession != null && readLoop != null)
            {
                NetReadLoopCompletion outcome = await serverSession.EndSessionAsync(readLoop).ConfigureAwait(false);
                LogReadLoopOutcome(Endpoint, outcome);
            }

            NetTelemetry.ConnectionClosed(Endpoint);
            slots.Release();
            connections.Exit();
        }
    }

    static void LogReadLoopOutcome(string endpoint, NetReadLoopCompletion outcome)
    {
        switch (outcome)
        {
            case NetReadLoopCompletion.EndOfStream:
            case NetReadLoopCompletion.SessionCancelled:
                return;
            case NetReadLoopCompletion.ClientDisconnected:
                NetHostLog.Information($"connection_closed endpoint={endpoint}: reason=client_reset");
                return;
            case NetReadLoopCompletion.FramingError:
                NetHostLog.Error($"connection_closed endpoint={endpoint}: reason=framing_rejected");
                return;
            default:
                NetHostLog.Error($"connection_closed endpoint={endpoint}: reason=unknown_read_outcome outcome={outcome}");
                return;
        }
    }

    static void LogHandlerFailure(string endpoint, Exception ex)
    {
        switch (ex)
        {
            case OperationCanceledException:
                NetHostLog.Error(
                    $"connection_handler_failed endpoint={endpoint}: {ex.GetType().Name} {ex.Message}");
                return;
            case IOException or SocketException:
                NetHostLog.Information(
                    $"connection_closed endpoint={endpoint}: reason={ex.GetType().Name} message={ex.Message}");
                return;
            default:
                NetHostLog.Error(
                    $"connection_handler_failed endpoint={endpoint}: {ex.GetType().Name} {ex.Message}");
                return;
        }
    }

    sealed class InFlightConnections
    {
        readonly object _sync = new();
        int _count;
        TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Enter()
        {
            lock (_sync)
            {
                if (_count == 0 && _drained.Task.IsCompleted)
                    _drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _count++;
            }
        }

        public void Exit()
        {
            lock (_sync)
            {
                if (--_count == 0)
                    _drained.TrySetResult();
            }
        }

        public Task WhenDrainedAsync()
        {
            lock (_sync)
                return _count == 0 ? Task.CompletedTask : _drained.Task;
        }
    }
}
using System.Net.Sockets;

namespace Fineage.Net.Host;

/// <summary>
/// Owns pre-auth and partial-frame guards plus the session token for one accepted server socket.
/// </summary>
public sealed class NetServerSession : IAsyncDisposable
{
    readonly CancellationTokenSource _session;
    readonly PreAuthenticationGuard _preAuth;
    readonly PartialFrameAssemblyGuard _partialAssembly;

    NetServerSession(
        NetConnection connection,
        PreAuthenticationGuard preAuth,
        PartialFrameAssemblyGuard partialAssembly,
        CancellationTokenSource session)
    {
        Connection = connection;
        _preAuth = preAuth;
        _partialAssembly = partialAssembly;
        _session = session;
    }

    public NetConnection Connection { get; }

    public PartialFrameAssemblyGuard PartialFrameAssembly => _partialAssembly;

    public CancellationToken Token => _session.Token;

    public static NetServerSession Open(
        TcpClient client,
        TcpConnectionAdmissionSettings settings,
        TimeProvider time,
        CancellationToken acceptCancellation,
        int inboxCapacity,
        string endpoint,
        int outboundCapacity)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);

        var preAuth = new PreAuthenticationGuard(
            acceptCancellation,
            settings.PreAuthenticationDeadline,
            time);
        var partialAssembly = new PartialFrameAssemblyGuard(
            preAuth.Token,
            settings.PartialFrameAssemblyDeadline,
            time);
        var session = CancellationTokenSource.CreateLinkedTokenSource(
            preAuth.Token,
            partialAssembly.Token);
        var connection = new NetConnection(
            client,
            inboxCapacity,
            settings,
            preAuth,
            endpoint,
            outboundCapacity);
        return new NetServerSession(connection, preAuth, partialAssembly, session);
    }

    public Task RunReadLoopAsync() =>
        Connection.RunReadLoopAsync(Token, _partialAssembly);

    public async Task CancelSessionAsync()
    {
        try { await _session.CancelAsync().ConfigureAwait(false); } catch (ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        try { await _session.CancelAsync().ConfigureAwait(false); } catch (ObjectDisposedException) { }
        await Connection.DisposeAsync().ConfigureAwait(false);
        _partialAssembly.Dispose();
        _preAuth.Dispose();
        _session.Dispose();
    }
}
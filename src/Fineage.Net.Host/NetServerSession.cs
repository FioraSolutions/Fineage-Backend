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
    int _ended;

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
        Stream transport,
        TcpConnectionAdmissionSettings settings,
        TimeProvider time,
        CancellationToken acceptCancellation,
        int inboxCapacity,
        string endpoint,
        int outboundCapacity)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(transport);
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
            transport,
            inboxCapacity,
            settings,
            preAuth,
            endpoint,
            outboundCapacity);
        return new NetServerSession(connection, preAuth, partialAssembly, session);
    }

    public Task<NetReadLoopCompletion> RunReadLoopAsync() =>
        Connection.RunReadLoopAsync(Token, _partialAssembly);

    public Task CancelSessionAsync() =>
        _session.IsCancellationRequested ? Task.CompletedTask : _session.CancelAsync();

    /// <summary>Cancels the session token, awaits the read loop, then disposes the socket and guards.</summary>
    public ValueTask<NetReadLoopCompletion> EndSessionAsync(Task<NetReadLoopCompletion> readLoop)
    {
        ArgumentNullException.ThrowIfNull(readLoop);
        if (!TryClaimSessionEnd())
            throw new InvalidOperationException("net_server_session_already_ended");

        return CompleteSessionAsync(readLoop);
    }

    public async ValueTask DisposeAsync()
    {
        if (!TryClaimSessionEnd())
            return;

        await CompleteSessionAsync(readLoop: null).ConfigureAwait(false);
    }

    bool TryClaimSessionEnd() => Interlocked.Exchange(ref _ended, 1) == 0;

    async ValueTask<NetReadLoopCompletion> CompleteSessionAsync(Task<NetReadLoopCompletion>? readLoop)
    {
        if (!_session.IsCancellationRequested)
            await _session.CancelAsync().ConfigureAwait(false);

        NetReadLoopCompletion outcome = readLoop != null
            ? await readLoop.ConfigureAwait(false)
            : NetReadLoopCompletion.SessionCancelled;

        await Connection.DisposeAsync().ConfigureAwait(false);
        _partialAssembly.Dispose();
        _preAuth.Dispose();
        _session.Dispose();
        return outcome;
    }
}
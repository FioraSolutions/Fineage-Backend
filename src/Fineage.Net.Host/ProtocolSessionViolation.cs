namespace Fineage.Net.Host;

/// <summary>Shared reject + disconnect path for protocol state and transition failures (#1314).</summary>
public static class ProtocolSessionViolation
{
    public static async Task RejectAndDisconnectAsync(
        NetConnection conn,
        Func<NetConnection, string, string, CancellationToken, Task> reject,
        string code,
        string message,
        CancellationToken ct)
    {
        await reject(conn, code, message, ct).ConfigureAwait(false);
        await conn.EndSessionForProtocolViolationAfterFlushAsync(message, ct).ConfigureAwait(false);
    }
}
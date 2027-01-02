using System.Collections.Concurrent;
using Fineage.Game.Punishment;
using Fineage.Net.Host;

namespace Fineage.Login.Net;

/// <summary>
/// One authenticated login TCP session per account. A new auth supersedes the prior connection on this login host.
/// </summary>
public sealed class LoginAccountSessionHub
{
    readonly ConcurrentDictionary<string, NetConnection> _live = new(StringComparer.OrdinalIgnoreCase);
    public void RegisterSuccessfulAuth(string account, NetConnection conn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentNullException.ThrowIfNull(conn);
        string key = AccountLoginNames.Require(account);
        while (true)
        {
            if (!_live.TryGetValue(key, out NetConnection? existing))
            {
                if (_live.TryAdd(key, conn))
                    return;
                continue;
            }

            if (ReferenceEquals(existing, conn))
                return;
            if (_live.TryUpdate(key, conn, existing))
            {
                DisconnectSuperseded(existing, key);
                return;
            }
        }
    }

    public void Unregister(string? account, NetConnection conn)
    {
        if (string.IsNullOrWhiteSpace(account))
            return;
        string key = account.Trim();
        if (_live.TryGetValue(key, out NetConnection? current) && ReferenceEquals(current, conn))
            _live.TryRemove(key, out _);
    }

    static void DisconnectSuperseded(NetConnection prior, string account)
    {
        try
        {
            prior.EndTransportAfterAuthFailure("account_login_elsewhere");
        }
        catch
        {
            // Supersede is best-effort; the prior socket may already be closing.
        }
    }
}
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Accounts;
using Fineage.Accounts.Security;

namespace Fineage.Login.Net;

public sealed partial class NetLoginServer
{
    public async Task HandleAsync(NetConnection conn, CancellationToken ct)
    {
        string? account = null;

        // Same guards the retired V2 lobby listener had: an idle or flooding client loses the slot.
        using var idle = new SessionIdleWatchdog(ct, _idleTimeout, _time);
        var rate = new MessageRateGate(_maxMessagesPerSecond);

        try
        {
            await foreach (var envelope in conn.Inbox.ReadAllAsync(idle.Token).ConfigureAwait(false))
            {
                if (!rate.TryConsume())
                {
                    SecurityEventLog.Write(
                        SecurityEvent.MessageRateLimited(SecurityEventSurfaces.LoginTcp, conn.RemoteEndPoint, account));
                    await RejectAsync(conn, "rate_limit", "Too many messages per second.", idle.Token, account)
                        .ConfigureAwait(false);
                    break;
                }

                if (conn.TransportAuthenticated)
                    idle.Touch();
                try
                {
                    if (!ProtocolStateGate.TryAdmit(ProtocolEndpoint.Login, envelope.Opcode, conn, out string gateCode, out string gateMessage))
                    {
                        await RejectAsync(conn, gateCode, gateMessage, idle.Token).ConfigureAwait(false);
                        await conn.EndSessionForProtocolViolationAfterFlushAsync(gateMessage, idle.Token).ConfigureAwait(false);
                        break;
                    }

                    switch (envelope.Opcode)
                    {
                        case NetOpcode.Hello:
                            await OnHelloAsync(conn, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.Auth:
                            account = await OnAuthAsync(conn, envelope, ct).ConfigureAwait(false) ?? account;
                            if (conn.TransportAuthenticated)
                                idle.Touch();
                            break;
                        case NetOpcode.ListServers:
                            await OnListServersAsync(conn, account, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SelectServer:
                            await OnSelectServerAsync(conn, account, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ListCharacters:
                            await OnListAsync(conn, account, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.CreateCharacter:
                            await OnCreateAsync(conn, account, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SelectCharacter:
                            await OnSelectAsync(conn, account, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.DeleteCharacter:
                            await OnDeleteAsync(conn, account, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RestoreCharacter:
                            await OnRestoreAsync(conn, account, envelope, ct).ConfigureAwait(false);
                            break;
                        default:
                            await RejectAsync(
                                    conn,
                                    "unknown_opcode",
                                    NetOpcodeTable.DescribeUnknown(envelope.Opcode),
                                    ct,
                                    account)
                                .ConfigureAwait(false);
                            await conn.EndSessionForProtocolViolationAfterFlushAsync(
                                NetOpcodeTable.DescribeUnknown(envelope.Opcode),
                                idle.Token).ConfigureAwait(false);
                            break;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    FineageLogging.Write(
                        "Fineage.Login",
                        "Information",
                        "log",
                        ("message", $"handler_error opcode={NetOpcodeTable.Format(envelope.Opcode)}: {ex}"));
                    await RejectAsync(conn, "handler_error", "An internal error occurred.", ct, account)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _accountSessions.Unregister(account, conn);
        }
    }

    async Task OnHelloAsync(NetConnection conn, PacketEnvelope envelope, CancellationToken ct)
    {
        var hello = NetCodec.DecodeHello(envelope.Payload);
        uint granted = ProtocolCapabilities.FeatureSession
            | ProtocolCapabilities.FeatureLobby
            | ProtocolCapabilities.FeatureServerSelect;
        if (!NetProtocol.TryAcceptHello(hello, granted, out uint featureFlags, out RejectMsg? reject))
        {
            await RejectAsync(conn, reject!.Code, reject.Message, ct).ConfigureAwait(false);
            return;
        }

        // Legacy Hello uses FeatureFlags==0 and receives the full granted mask, but server select is
        // opt-in: only clients that set FeatureServerSelect in Hello enter the pick-a-shard lobby gate.
        if ((hello.FeatureFlags & ProtocolCapabilities.FeatureServerSelect) == 0)
            featureFlags &= ~ProtocolCapabilities.FeatureServerSelect;

        conn.HelloCompleted = true;
        conn.FeatureFlags = featureFlags;

        await conn.SendAsync(
            NetOpcode.HelloAck,
            NetCodec.EncodeHelloAck(new HelloAckMsg
            {
                Major = PacketEnvelope.ProtocolMajor,
                Minor = PacketEnvelope.ProtocolMinor,
                FeatureFlags = conn.FeatureFlags,
                ServerName = "fineage-login-net"
            }),
            ct: ct).ConfigureAwait(false);
    }

    async Task<string?> OnAuthAsync(NetConnection conn, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        var auth = NetCodec.DecodeAuth(envelope.Payload);
        LoginResult<string> result;
        if (auth.RegisterIfMissing && !_service.AccountExists(auth.Account))
        {
            if (!LoginLoadTestSettings.AllowsRegisterIfMissing(auth.Account, auth.Password, registerIfMissing: true))
            {
                result = LoginResult<string>.Fail("register_denied", "Auto-registration is not enabled for this account.");
            }
            else
                result = _service.Register(auth.Account, auth.Password);
        }
        else
            result = await _service
                .LoginAsync(
                    auth.Account,
                    auth.Password,
                    conn.RemoteEndPoint ?? throw new InvalidOperationException("login_peer_address_missing"),
                    ct)
                .ConfigureAwait(false);

        if (result.Ok && result.Value != null)
            _service.RememberLanguage(result.Value, auth.Language);

        if (result.Ok && result.Value != null)
            conn.MarkTransportAuthenticated();

        await conn.SendAsync(
            NetOpcode.AuthResult,
            NetCodec.EncodeAuthResult(new AuthResultMsg
            {
                Ok = result.Ok,
                Code = result.Code,
                Message = result.Message,
                Account = result.Ok ? result.Value! : auth.Account
            }),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);

        if (result.Ok && result.Value != null)
        {
            SecurityEventLog.Write(
                SecurityEvent.AuthSuccess(SecurityEventSurfaces.LoginTcp, conn.RemoteEndPoint, result.Value));
            if (!conn.SessionState.TryTransition(ProtocolSessionState.Connected, ProtocolSessionState.Authenticated))
            {
                await ProtocolSessionViolation.RejectAndDisconnectAsync(
                    conn,
                    RejectAsync,
                    "protocol_state",
                    "Login auth completed in an unexpected session state.",
                    ct).ConfigureAwait(false);
                return null;
            }

            if (!ServerSelectNegotiated(conn))
                conn.LoginSelectedServerId = _catalog.DefaultServerId;

            _accountSessions.RegisterSuccessfulAuth(result.Value, conn);
            return result.Value;
        }

        if (string.Equals(result.Code, "rate_limited", StringComparison.Ordinal))
        {
            SecurityEventLog.Write(
                SecurityEvent.AuthRefused(
                    SecurityEventSurfaces.LoginTcp,
                    conn.RemoteEndPoint,
                    auth.Account,
                    result.Code));
        }
        else
        {
            SecurityEventLog.Write(
                SecurityEvent.AuthFailure(
                    SecurityEventSurfaces.LoginTcp,
                    conn.RemoteEndPoint,
                    auth.Account,
                    result.Code));
        }

        await conn.EndTransportAfterAuthFailureAfterFlushAsync($"auth_failed code={result.Code}", ct)
            .ConfigureAwait(false);
        return null;
    }

    async Task OnListAsync(NetConnection conn, string? account, CancellationToken ct)
    {
        RequireHello(conn);
        if (account == null)
        {
            await RejectAsync(conn, "auth_required", "Login required.", ct, account).ConfigureAwait(false);
            return;
        }

        if (!await EnsureServerChosenAsync(conn, account, ct).ConfigureAwait(false))
            return;

        var list = _service.List(account);
        if (!list.Ok)
        {
            await RejectAsync(conn, list.Code, list.Message, ct, account).ConfigureAwait(false);
            return;
        }

        await conn.SendAsync(
            NetOpcode.CharacterRoster,
            NetCodec.EncodeCharacterRoster(ToRoster(list.Value!)),
            ct: ct).ConfigureAwait(false);
    }

    static void RequireHello(NetConnection conn)
    {
        if (!conn.HelloCompleted)
            throw new InvalidOperationException("hello_required");
    }

    static Task RejectAsync(NetConnection conn, string code, string message, CancellationToken ct) =>
        RejectAsync(conn, code, message, ct, account: null);

    static Task RejectAsync(NetConnection conn, string code, string message, CancellationToken ct, string? account)
    {
        NetTelemetry.PacketRejected("login");
        SecurityEventLog.Write(
            SecurityEvent.ProtocolRejected(SecurityEventSurfaces.LoginTcp, conn.RemoteEndPoint, account, code));
        return conn.SendAsync(NetOpcode.Reject, NetCodec.EncodeReject(new RejectMsg { Code = code, Message = message }), ct: ct);
    }
}

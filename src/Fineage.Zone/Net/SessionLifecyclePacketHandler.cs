using System.Net;
using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Game.Punishment;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.Chat;
using Fineage.Zone.World;
using NetHelloAck = Fineage.Net.Contract.HelloAckMsg;

namespace Fineage.Zone.Net;

/// <summary>
/// Hello / ZoneAuth / EnterWorld extracted from <see cref="NetZoneServer"/> (B2b / #353).
/// Presence Register after auth stays on the connection loop (local registeredObjectId).
/// </summary>
sealed partial class SessionLifecyclePacketHandler
{
    readonly IHandoffStore _handoff;
    readonly IAccountStore _accounts;
    readonly CharacterLobbyService _lobby;
    readonly ZoneWorld _world;
    readonly EntityIdMap _ids;
    readonly NetPresenceHub _presence;
    readonly Func<DateTimeOffset> _clock;
    readonly Func<ZoneEntity, int> _playerSpawnPAtkSpd;
    readonly Func<ZoneEntity, int> _playerSpawnMAtkSpd;
    readonly Func<NetConnection, string, string, CancellationToken, Task> _reject;
    readonly AuthThrottlePolicy _authThrottle;
    readonly AccountBanGate _accountBans;

    public SessionLifecyclePacketHandler(
        IHandoffStore handoff,
        IAccountStore accounts,
        CharacterLobbyService lobby,
        ZoneWorld world,
        EntityIdMap ids,
        NetPresenceHub presence,
        Func<DateTimeOffset> clock,
        Func<ZoneEntity, int> playerSpawnPAtkSpd,
        Func<NetConnection, string, string, CancellationToken, Task> reject,
        Func<ZoneEntity, int> playerSpawnMAtkSpd,
        AuthThrottlePolicy authThrottle,
        AccountBanGate accountBans)
    {
        _handoff = handoff ?? throw new ArgumentNullException(nameof(handoff));
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        _lobby = lobby ?? throw new ArgumentNullException(nameof(lobby));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _presence = presence ?? throw new ArgumentNullException(nameof(presence));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _playerSpawnPAtkSpd = playerSpawnPAtkSpd ?? throw new ArgumentNullException(nameof(playerSpawnPAtkSpd));
        _playerSpawnMAtkSpd = playerSpawnMAtkSpd ?? throw new ArgumentNullException(nameof(playerSpawnMAtkSpd));
        _reject = reject ?? throw new ArgumentNullException(nameof(reject));
        _authThrottle = authThrottle ?? throw new ArgumentNullException(nameof(authThrottle));
        _accountBans = accountBans ?? throw new ArgumentNullException(nameof(accountBans));
    }

    public async Task OnHelloAsync(NetConnection conn, PacketEnvelope envelope, CancellationToken ct)
    {
        var hello = NetCodec.DecodeHello(envelope.Payload);
        uint granted = ProtocolCapabilities.FeatureSession
            | ProtocolCapabilities.FeatureWorldPresence
            | ProtocolCapabilities.FeaturePing
            | ProtocolCapabilities.FeatureZoneHealthProbe;
        if (!NetProtocol.TryAcceptHello(hello, granted, out uint featureFlags, out RejectMsg? reject))
        {
            await _reject(conn, reject!.Code, reject.Message, ct).ConfigureAwait(false);
            return;
        }

        // Legacy Hello uses FeatureFlags==0 and receives the full granted mask, but zone health
        // probe is opt-in: only connections that set FeatureZoneHealthProbe in Hello may ping/auth-lock.
        if ((hello.FeatureFlags & ProtocolCapabilities.FeatureZoneHealthProbe) == 0)
            featureFlags &= ~ProtocolCapabilities.FeatureZoneHealthProbe;

        conn.HelloCompleted = true;
        conn.FeatureFlags = featureFlags;
        conn.ZoneHealthProbe = (featureFlags & ProtocolCapabilities.FeatureZoneHealthProbe) != 0;

        await conn.SendAsync(
            NetOpcode.HelloAck,
            NetCodec.EncodeHelloAck(new NetHelloAck
            {
                Major = PacketEnvelope.ProtocolMajor,
                Minor = PacketEnvelope.ProtocolMinor,
                FeatureFlags = conn.FeatureFlags,
                ServerName = "fineage-zone-net"
            }),
            ct: ct).ConfigureAwait(false);
    }

    public async Task<EntityId> OnAuthAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        RequireHello(conn);

        // A session authenticates once. Re-authing would silently swap a live character for another
        // handoff inside the same connection, so refuse it the way the retired V2 listener did.
        if (zoneSession.Bound && zoneSession.InWorld)
        {
            SecurityEventLog.Write(
                SecurityEvent.HandoffRejected(
                    SecurityEventSurfaces.ZoneTcp,
                    conn.RemoteEndPoint,
                    zoneSession.Account,
                    "already_authenticated"));
            Console.Error.WriteLine($"[ZONE] auth rejected already_authenticated account={zoneSession.Account} char={zoneSession.ObjectId} name={zoneSession.Name}");
            await _reject(conn, "already_authenticated", "This session already completed zone auth.", ct)
                .ConfigureAwait(false);
            return default;
        }

        var auth = NetCodec.DecodeZoneAuth(envelope.Payload);
        if (string.IsNullOrWhiteSpace(auth.Account))
        {
            RollBackFailedLobbyAuth(conn, zoneSession);
            await _reject(conn, "bad_request", "Auth account is required.", ct).ConfigureAwait(false);
            return default;
        }

        string accountKey = auth.Account.Trim().ToLowerInvariant();
        EndPoint remote = conn.RemoteEndPoint ?? throw new InvalidOperationException("zone_auth_peer_address_missing");
        if (await _authThrottle.EvaluateBeforeAttemptAsync(remote, accountKey, ct).ConfigureAwait(false) ==
            AuthThrottleVerdict.Reject)
        {
            await conn.SendAsync(
                NetOpcode.ZoneAuthResult,
                NetCodec.EncodeZoneAuthResult(new ZoneAuthResultMsg
                {
                    Ok = false,
                    Code = "rate_limited",
                    Message = "Too many failed logins. Try again later."
                }),
                envelope.RequestSequence,
                ct).ConfigureAwait(false);
            RollBackFailedLobbyAuth(conn, zoneSession);
            await conn.EndTransportAfterAuthFailureAfterFlushAsync("zone_auth_rate_limited", ct).ConfigureAwait(false);
            return default;
        }

        // A restart keeps the account on this connection. A ticket for a different account is not a new login.
        if (!string.IsNullOrEmpty(zoneSession.Account)
            && !string.Equals(zoneSession.Account, auth.Account, StringComparison.OrdinalIgnoreCase))
        {
            ZoneLog.Error(
                $"[zone] auth refused: connection holds account {zoneSession.Account}, ticket is {auth.Account}");
            RollBackFailedLobbyAuth(conn, zoneSession);
            await _reject(conn, "account_held", "This connection is still signed in to another account.", ct)
                .ConfigureAwait(false);
            return default;
        }

        var status = _handoff.TryConsume(auth.Token, auth.Account, _clock(), out var parsed);
        if (status == ZoneTicketConsumeStatus.AccountBanned)
        {
            SecurityEventLog.Write(
                SecurityEvent.HandoffRejected(
                    SecurityEventSurfaces.ZoneTcp,
                    conn.RemoteEndPoint,
                    auth.Account,
                    "account_banned"));
            Console.Error.WriteLine($"[ZONE] auth rejected account_banned account={auth.Account}");
            await conn.SendAsync(
                NetOpcode.ZoneAuthResult,
                NetCodec.EncodeZoneAuthResult(new ZoneAuthResultMsg
                {
                    Ok = false,
                    Code = "account_banned",
                    Message = "This account is banned from login."
                }),
                envelope.RequestSequence,
                ct).ConfigureAwait(false);
            RollBackFailedLobbyAuth(conn, zoneSession);
            return default;
        }

        if (status == ZoneTicketConsumeStatus.SessionLeaseDenied)
        {
            Console.Error.WriteLine($"[ZONE] auth rejected session_lease_denied account={auth.Account}");
            await conn.SendAsync(
                NetOpcode.ZoneAuthResult,
                NetCodec.EncodeZoneAuthResult(new ZoneAuthResultMsg
                {
                    Ok = false,
                    Code = "session_lease_denied",
                    Message = "Another live session holds this account."
                }),
                envelope.RequestSequence,
                ct).ConfigureAwait(false);
            RollBackFailedLobbyAuth(conn, zoneSession);
            return default;
        }

        if (status == ZoneTicketConsumeStatus.Expired)
        {
            SecurityEventLog.Write(
                SecurityEvent.HandoffRejected(
                    SecurityEventSurfaces.ZoneTcp,
                    conn.RemoteEndPoint,
                    auth.Account,
                    "handoff_expired"));
            Console.Error.WriteLine($"[ZONE] auth rejected handoff_expired account={auth.Account}");
            _authThrottle.RegisterFailure(remote, accountKey);
            await conn.SendAsync(
                NetOpcode.ZoneAuthResult,
                NetCodec.EncodeZoneAuthResult(new ZoneAuthResultMsg
                {
                    Ok = false,
                    Code = "handoff_expired",
                    Message = "Handoff token has expired."
                }),
                envelope.RequestSequence,
                ct).ConfigureAwait(false);
            RollBackFailedLobbyAuth(conn, zoneSession);
            return default;
        }

        if (status != ZoneTicketConsumeStatus.Ok || parsed == null)
        {
            SecurityEventLog.Write(
                SecurityEvent.HandoffRejected(
                    SecurityEventSurfaces.ZoneTcp,
                    conn.RemoteEndPoint,
                    auth.Account,
                    status.ToString()));
            Console.Error.WriteLine($"[ZONE] auth rejected invalid_credentials status={status} account={auth.Account}");
            _authThrottle.RegisterFailure(remote, accountKey);
            await conn.SendAsync(
                NetOpcode.ZoneAuthResult,
                NetCodec.EncodeZoneAuthResult(new ZoneAuthResultMsg
                {
                    Ok = false,
                    Code = "invalid_credentials",
                    Message = "Handoff token was rejected."
                }),
                envelope.RequestSequence,
                ct).ConfigureAwait(false);
            RollBackFailedLobbyAuth(conn, zoneSession);
            await conn.EndTransportAfterAuthFailureAfterFlushAsync("zone_auth_invalid_credentials", ct)
                .ConfigureAwait(false);
            return default;
        }

        if (zoneSession.InWorld)
            await _world.LeaveAsync(zoneSession, ct).ConfigureAwait(false);
        else if (zoneSession.ObjectId != 0)
            _world.ReleasePreEnterCharacterLease(zoneSession);
        zoneSession.BindAuth(
            parsed.CharacterId,
            parsed.Account,
            parsed.CharacterName,
            parsed.ClassId,
            parsed.SessionFence,
            parsed.Race,
            parsed.Sex);
        if (conn.RemoteEndPoint is not null
            && TcpPeerKeys.TryGetLimiterKeys(conn.RemoteEndPoint, out string ipKey, out string subnetKey))
        {
            zoneSession.ClientIpKey = ipKey;
            zoneSession.ClientSubnetKey = subnetKey;
        }
        await _world.SupersedeAccountSessionAsync(zoneSession, parsed.SessionFence, ct).ConfigureAwait(false);
        uint generation = _ids.BeginLife(parsed.CharacterId);
        var entityId = EntityId.FromObjectId(parsed.CharacterId, generation);
        conn.MarkTransportAuthenticated();

        await conn.SendAsync(
            NetOpcode.ZoneAuthResult,
            NetCodec.EncodeZoneAuthResult(new ZoneAuthResultMsg
            {
                Ok = true,
                EntityValue = entityId.Value,
                EntityGeneration = generation
            }),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);

        SecurityEventLog.Write(
            SecurityEvent.HandoffConsumed(
                SecurityEventSurfaces.ZoneTcp,
                conn.RemoteEndPoint,
                parsed.Account,
                parsed.CharacterId));
        if (!TryMarkCharacterSelected(conn))
        {
            await ProtocolSessionViolation.RejectAndDisconnectAsync(
                conn,
                _reject,
                "protocol_state",
                "Zone auth completed in an unexpected session state.",
                ct).ConfigureAwait(false);
            return default;
        }

        _authThrottle.RegisterSuccess(remote, parsed.Account);
        Console.WriteLine(
            $"[ZONE] auth ok account={parsed.Account} char={parsed.CharacterId} name={parsed.CharacterName} entity={entityId.Value}");
        return entityId;
    }

    /// <summary>
    /// Persist the character, drop the character binding, keep the account, then send the lobby roster.
    /// The roster is built only after <see cref="LeaveAsync"/> returns, so the saved row is what the lobby shows.
    /// </summary>
    public async Task<RestartSessionOutcome> OnRestartAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        EntityId self,
        int registeredObjectId,
        CancellationToken ct)
    {
        string? refusal = await _world.RestartRefusalAsync(zoneSession, ct).ConfigureAwait(false);
        if (refusal != null)
        {
            await conn.SendAsync(
                NetOpcode.RestartResponse,
                NetCodec.EncodeRestartResponse(new RestartResponseMsg { Ok = false, Code = refusal }),
                ct: ct).ConfigureAwait(false);
            return RestartSessionOutcome.Refused;
        }

        if (!conn.SessionState.TryTransition(ProtocolSessionState.InWorld, ProtocolSessionState.LeavingWorld))
        {
            await ProtocolSessionViolation.RejectAndDisconnectAsync(
                conn,
                _reject,
                "protocol_state",
                "Restart requested outside the in-world session state.",
                ct).ConfigureAwait(false);
            return RestartSessionOutcome.Refused;
        }

        bool left = await LeaveAsync(zoneSession, self, registeredObjectId, conn).ConfigureAwait(false);
        if (!left)
        {
            ZoneLog.Error(
                $"[restart] save failed account={zoneSession.Account} char={zoneSession.ObjectId} name={zoneSession.Name}");
            await conn.SendAsync(
                NetOpcode.RestartResponse,
                NetCodec.EncodeRestartResponse(new RestartResponseMsg { Ok = false, Code = RestartProtocol.SaveFailed }),
                ct: ct).ConfigureAwait(false);
            await conn.EndSessionForProtocolViolationAfterFlushAsync("restart_save_failed", ct).ConfigureAwait(false);
            return RestartSessionOutcome.SaveFailed;
        }

        zoneSession.ReturnToLobby();
        if (!conn.SessionState.TryTransition(ProtocolSessionState.LeavingWorld, ProtocolSessionState.Authenticated))
        {
            await ProtocolSessionViolation.RejectAndDisconnectAsync(
                conn,
                _reject,
                "protocol_state",
                "Restart finished in an unexpected session state.",
                ct).ConfigureAwait(false);
            return RestartSessionOutcome.SaveFailed;
        }

        LobbyCharacterRow[] rows = _world.RosterAfterRestart(zoneSession);
        await conn.SendAsync(
            NetOpcode.RestartResponse,
            NetCodec.EncodeRestartResponse(new RestartResponseMsg { Ok = true }),
            ct: ct).ConfigureAwait(false);
        await conn.SendAsync(
            NetOpcode.CharacterRoster,
            NetCodec.EncodeCharacterRoster(new CharacterRosterMsg { Characters = ToNet(rows) }),
            ct: ct).ConfigureAwait(false);
        return RestartSessionOutcome.LeftToLobby;
    }

    void RollBackFailedLobbyAuth(NetConnection conn, ZoneSession zoneSession)
    {
        if (zoneSession.InWorld)
            return;
        if (zoneSession.ObjectId != 0)
            _world.ReleasePreEnterCharacterLease(zoneSession);
        if (conn.SessionState.Current != ProtocolSessionState.CharacterSelected)
            return;
        zoneSession.ReturnToLobby();
        conn.SessionState.TryTransition(ProtocolSessionState.CharacterSelected, ProtocolSessionState.Authenticated);
    }

    static CharacterSummaryNet[] ToNet(LobbyCharacterRow[] rows)
    {
        var net = new CharacterSummaryNet[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            net[i] = new CharacterSummaryNet
            {
                CharacterId = row.CharacterId,
                Slot = row.Slot,
                Name = row.Name,
                ClassId = row.ClassId,
                Race = row.Race,
                Sex = row.Sex,
                Level = row.Level,
                Hp = row.Hp,
                MaxHp = row.MaxHp,
                Mp = row.Mp,
                MaxMp = row.MaxMp,
                HairStyle = row.HairStyle,
                HairColor = row.HairColor,
                Face = row.Face,
                PendingDelete = row.PendingDelete,
                X = row.X,
                Y = row.Y,
                Z = row.Z,
                DeleteSecondsLeft = row.DeleteSecondsLeft,
                IsLastPlayed = row.IsLastPlayed,
                CurCp = row.CurCp,
                MaxCp = row.MaxCp,
                Exp = row.Exp,
                Sp = row.Sp,
                Karma = row.Karma,
                WeaponItemId = row.WeaponItemId,
                WeaponEnchant = row.WeaponEnchant,
                Paperdoll = row.Paperdoll
            };
        }
        return net;
    }

    static bool TryMarkCharacterSelected(NetConnection conn) =>
        conn.SessionState.TryTransition(ProtocolSessionState.Connected, ProtocolSessionState.CharacterSelected)
        || conn.SessionState.TryTransition(ProtocolSessionState.Authenticated, ProtocolSessionState.CharacterSelected)
        || conn.SessionState.TryTransition(ProtocolSessionState.CharacterSelected, ProtocolSessionState.CharacterSelected);
}

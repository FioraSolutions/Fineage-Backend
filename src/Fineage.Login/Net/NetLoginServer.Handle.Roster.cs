using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Accounts;
using Fineage.Accounts.Security;

namespace Fineage.Login.Net;

public sealed partial class NetLoginServer
{
    async Task OnCreateAsync(NetConnection conn, string? account, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        if (account == null)
        {
            await RejectAsync(conn, "auth_required", "Login required.", ct, account).ConfigureAwait(false);
            return;
        }

        if (!await EnsureServerChosenAsync(conn, account, ct).ConfigureAwait(false))
            return;

        var req = NetCodec.DecodeCreateCharacter(envelope.Payload);
        var created = _service.CreateHuman(
            account,
            req.Name,
            req.ClassId,
            req.Race,
            req.Sex,
            req.HairStyle,
            req.HairColor,
            req.Face);

        CharacterSummaryNet? summary = null;
        if (created.Ok)
        {
            var roster = _service.List(account);
            int slot = 0;
            if (roster.Ok)
            {
                for (int i = 0; i < roster.Value!.Count; i++)
                {
                    if (roster.Value[i].Id == created.Value!.Id)
                    {
                        slot = i;
                        break;
                    }
                }
            }

            summary = ToSummary(created.Value!, slot);
        }

        await conn.SendAsync(
            NetOpcode.CreateResult,
            NetCodec.EncodeCreateResult(new CreateResultMsg
            {
                Ok = created.Ok,
                Code = created.Code,
                Message = created.Message,
                Character = summary
            }),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);

        if (created.Ok)
            await OnListAsync(conn, account, ct).ConfigureAwait(false);
    }

    async Task OnSelectAsync(NetConnection conn, string? account, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        if (account == null)
        {
            await RejectAsync(conn, "auth_required", "Login required.", ct, account).ConfigureAwait(false);
            return;
        }

        if (!await EnsureServerChosenAsync(conn, account, ct).ConfigureAwait(false))
            return;

        var req = NetCodec.DecodeSelectCharacter(envelope.Payload);
        var selected = _service.Select(account, req.CharacterId, req.Name, req.Slot);
        if (!selected.Ok)
        {
            await RejectAsync(conn, selected.Code, selected.Message, ct, account).ConfigureAwait(false);
            return;
        }

        var ticket = selected.Value!;
        SecurityEventLog.Write(
            SecurityEvent.HandoffIssued(
                SecurityEventSurfaces.LoginTcp,
                conn.RemoteEndPoint,
                ticket.Account,
                ticket.CharacterId));
        await conn.SendAsync(
            NetOpcode.Handoff,
            NetCodec.EncodeHandoff(new HandoffMsg
            {
                Account = ticket.Account,
                CharacterId = ticket.CharacterId,
                CharacterName = ticket.CharacterName,
                ClassId = ticket.ClassId,
                Race = ticket.Race,
                Sex = ticket.Sex,
                Token = ticket.Token,
                ExpiresUnixSeconds = ticket.ExpiresUnixSeconds,
                ZoneHost = _zoneHost,
                ZonePort = _zonePort
            }),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
        if (!conn.SessionState.TryTransition(ProtocolSessionState.Authenticated, ProtocolSessionState.CharacterSelected))
        {
            await ProtocolSessionViolation.RejectAndDisconnectAsync(
                conn,
                RejectAsync,
                "protocol_state",
                "Character select completed in an unexpected session state.",
                ct).ConfigureAwait(false);
        }
    }

    async Task OnDeleteAsync(NetConnection conn, string? account, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        if (account == null)
        {
            await RejectAsync(conn, "auth_required", "Login required.", ct, account).ConfigureAwait(false);
            return;
        }

        if (!await EnsureServerChosenAsync(conn, account, ct).ConfigureAwait(false))
            return;

        var req = NetCodec.DecodeDeleteCharacter(envelope.Payload);
        var result = _service.Delete(account, req.Slot, req.CharacterId);
        if (!result.Ok || result.Value == null)
        {
            await conn.SendAsync(
                NetOpcode.DeleteResult,
                NetCodec.EncodeDeleteResult(LobbyWireResponses.DeleteFailed(
                    result.Code,
                    result.Message,
                    req.Slot,
                    req.CharacterId)),
                envelope.RequestSequence,
                ct).ConfigureAwait(false);
            await SendRosterAsync(conn, account, ct).ConfigureAwait(false);
            return;
        }

        // The client redraws from the roster, not from the reply, so send it after the ack.
        await conn.SendAsync(
            NetOpcode.DeleteResult,
            NetCodec.EncodeDeleteResult(LobbyWireResponses.DeleteSucceeded(result.Value)),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
        await SendRosterAsync(conn, account, ct).ConfigureAwait(false);
    }

    async Task OnRestoreAsync(NetConnection conn, string? account, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        if (account == null)
        {
            await RejectAsync(conn, "auth_required", "Login required.", ct, account).ConfigureAwait(false);
            return;
        }

        if (!await EnsureServerChosenAsync(conn, account, ct).ConfigureAwait(false))
            return;

        var req = NetCodec.DecodeRestoreCharacter(envelope.Payload);
        var result = _service.RestoreOutcome(account, req.Slot, req.CharacterId);
        if (!result.Ok || result.Value == null)
        {
            await conn.SendAsync(
                NetOpcode.DeleteResult,
                NetCodec.EncodeDeleteResult(LobbyWireResponses.DeleteFailed(
                    result.Code,
                    result.Message,
                    req.Slot,
                    req.CharacterId)),
                envelope.RequestSequence,
                ct).ConfigureAwait(false);
            await SendRosterAsync(conn, account, ct).ConfigureAwait(false);
            return;
        }

        await conn.SendAsync(
            NetOpcode.DeleteResult,
            NetCodec.EncodeDeleteResult(LobbyWireResponses.RestoreSucceeded(result.Value)),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
        await SendRosterAsync(conn, account, ct).ConfigureAwait(false);
    }

    Task SendRosterAsync(NetConnection conn, string account, CancellationToken ct)
    {
        var list = _service.List(account);
        if (!list.Ok)
            return RejectAsync(conn, list.Code, list.Message, ct, account);

        return conn.SendAsync(
            NetOpcode.CharacterRoster,
            NetCodec.EncodeCharacterRoster(ToRoster(list.Value!)),
            ct: ct);
    }

    CharacterRosterMsg ToRoster(IReadOnlyList<CharacterRecord> characters)
    {
        var now = _clock();
        int lastPlayedId = LoginService.LastPlayedId(characters);
        var rows = new CharacterSummaryNet[characters.Count];
        for (int i = 0; i < characters.Count; i++)
            rows[i] = ToSummary(characters[i], i, now, lastPlayedId);
        return new CharacterRosterMsg { Characters = rows };
    }

    CharacterSummaryNet ToSummary(CharacterRecord c, int slot, DateTimeOffset? now = null, int? lastPlayedId = null)
    {
        var row = LobbyRoster.Row(c, slot, now ?? _clock(), lastPlayedId ?? 0);
        return ToNet(row);
    }

    internal static CharacterSummaryNet ToNet(LobbyCharacterRow row) => new()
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

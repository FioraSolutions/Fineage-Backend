using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;

namespace Fineage.Zone.Net;

sealed partial class SessionLifecyclePacketHandler
{
    public async Task OnListAsync(NetConnection conn, ZoneSession zoneSession, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        string? account = await LobbyAccountOrRejectAsync(conn, zoneSession, ct).ConfigureAwait(false);
        if (account == null)
            return;

        var list = _lobby.List(account);
        if (!list.Ok)
        {
            await _reject(conn, list.Code, list.Message, ct).ConfigureAwait(false);
            return;
        }

        await conn.SendAsync(
            NetOpcode.CharacterRoster,
            NetCodec.EncodeCharacterRoster(ToRoster(list.Value!)),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
    }

    public async Task OnCreateAsync(NetConnection conn, ZoneSession zoneSession, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        string? account = await LobbyAccountOrRejectAsync(conn, zoneSession, ct).ConfigureAwait(false);
        if (account == null)
            return;

        var req = NetCodec.DecodeCreateCharacter(envelope.Payload);
        var created = _lobby.CreateHuman(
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
            var roster = _lobby.List(account);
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
            await SendLobbyRosterAsync(conn, zoneSession.Account, ct).ConfigureAwait(false);
    }

    public async Task OnSelectAsync(NetConnection conn, ZoneSession zoneSession, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        string? account = await LobbyAccountOrRejectAsync(conn, zoneSession, ct).ConfigureAwait(false);
        if (account == null)
            return;

        var req = NetCodec.DecodeSelectCharacter(envelope.Payload);
        if (await RejectIfLobbyAccountBannedAsync(conn, account, ct).ConfigureAwait(false))
            return;

        var selected = _lobby.Select(account, req.CharacterId, req.Name, req.Slot);
        if (!selected.Ok)
        {
            await _reject(conn, selected.Code, selected.Message, ct).ConfigureAwait(false);
            return;
        }

        var ticket = selected.Value!;
        SecurityEventLog.Write(
            SecurityEvent.HandoffIssued(
                SecurityEventSurfaces.ZoneTcp,
                conn.RemoteEndPoint,
                ticket.Account,
                ticket.CharacterId));
        await conn.SendAsync(
            NetOpcode.Handoff,
            NetCodec.EncodeHandoff(new Fineage.Net.Contract.HandoffMsg
            {
                Account = ticket.Account,
                CharacterId = ticket.CharacterId,
                CharacterName = ticket.CharacterName,
                ClassId = ticket.ClassId,
                Race = ticket.Race,
                Sex = ticket.Sex,
                Token = ticket.Token,
                ExpiresUnixSeconds = ticket.ExpiresUnixSeconds,
                ZoneHost = ZoneHandoff.AdvertiseHost,
                ZonePort = ZoneHandoff.AdvertisePort
            }),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
    }

    public async Task OnDeleteAsync(NetConnection conn, ZoneSession zoneSession, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        string? account = await LobbyAccountOrRejectAsync(conn, zoneSession, ct).ConfigureAwait(false);
        if (account == null)
            return;

        var req = NetCodec.DecodeDeleteCharacter(envelope.Payload);
        var result = _lobby.Delete(account, req.Slot, req.CharacterId);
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
            await SendLobbyRosterAsync(conn, zoneSession.Account, ct).ConfigureAwait(false);
            return;
        }

        await conn.SendAsync(
            NetOpcode.DeleteResult,
            NetCodec.EncodeDeleteResult(LobbyWireResponses.DeleteSucceeded(result.Value)),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
        await SendLobbyRosterAsync(conn, zoneSession.Account, ct).ConfigureAwait(false);
    }

    public async Task OnRestoreAsync(NetConnection conn, ZoneSession zoneSession, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        string? account = await LobbyAccountOrRejectAsync(conn, zoneSession, ct).ConfigureAwait(false);
        if (account == null)
            return;

        var req = NetCodec.DecodeRestoreCharacter(envelope.Payload);
        var result = _lobby.Restore(account, req.Slot, req.CharacterId);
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
            await SendLobbyRosterAsync(conn, zoneSession.Account, ct).ConfigureAwait(false);
            return;
        }

        await conn.SendAsync(
            NetOpcode.DeleteResult,
            NetCodec.EncodeDeleteResult(LobbyWireResponses.RestoreSucceeded(result.Value)),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
        await SendLobbyRosterAsync(conn, zoneSession.Account, ct).ConfigureAwait(false);
    }

    async Task SendLobbyRosterAsync(NetConnection conn, string account, CancellationToken ct)
    {
        var list = _lobby.List(account);
        if (!list.Ok)
        {
            await _reject(conn, list.Code, list.Message, ct).ConfigureAwait(false);
            return;
        }

        await conn.SendAsync(
            NetOpcode.CharacterRoster,
            NetCodec.EncodeCharacterRoster(ToRoster(list.Value!)),
            ct: ct).ConfigureAwait(false);
    }

    async Task<bool> RejectIfLobbyAccountBannedAsync(NetConnection conn, string account, CancellationToken ct)
    {
        long nowUnixMs = _clock().ToUnixTimeMilliseconds();
        if (!_accountBans.IsAccountLoginBanned(account, nowUnixMs, out string banMessage))
            return false;
        await _reject(conn, "account_banned", banMessage, ct).ConfigureAwait(false);
        return true;
    }

    async Task<string?> LobbyAccountOrRejectAsync(NetConnection conn, ZoneSession zoneSession, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(zoneSession.Account))
        {
            await _reject(conn, "auth_required", "Login required.", ct).ConfigureAwait(false);
            return null;
        }

        return zoneSession.Account;
    }

    CharacterRosterMsg ToRoster(IReadOnlyList<CharacterRecord> characters)
    {
        var now = _clock();
        int lastPlayedId = LobbyRoster.LastPlayedId(characters);
        var rows = new CharacterSummaryNet[characters.Count];
        for (int i = 0; i < characters.Count; i++)
            rows[i] = ToSummary(characters[i], i, now, lastPlayedId);
        return new CharacterRosterMsg { Characters = rows };
    }

    CharacterSummaryNet ToSummary(CharacterRecord c, int slot, DateTimeOffset? now = null, int? lastPlayedId = null)
    {
        var row = LobbyRoster.Row(c, slot, now ?? _clock(), lastPlayedId ?? 0);
        return ToSummaryNet(row);
    }

    static CharacterSummaryNet ToSummaryNet(LobbyCharacterRow row) => new()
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
using Fineage.Net.Contract;
using Fineage.Net.Host;

namespace Fineage.Login.Net;

public sealed partial class NetLoginServer
{
    static bool ServerSelectNegotiated(NetConnection conn) =>
        (conn.FeatureFlags & ProtocolCapabilities.FeatureServerSelect) != 0;

    static bool ServerChosen(NetConnection conn) =>
        !ServerSelectNegotiated(conn) || conn.LoginSelectedServerId != 0;

    async Task OnListServersAsync(NetConnection conn, string? account, CancellationToken ct)
    {
        RequireHello(conn);
        if (account == null)
        {
            await RejectAsync(conn, "auth_required", "Login required.", ct, account).ConfigureAwait(false);
            return;
        }

        ServerListMsg list = await _catalog.BuildListAsync(_service, account, _zoneStatus, ct).ConfigureAwait(false);
        await conn.SendAsync(NetOpcode.ServerList, NetCodec.EncodeServerList(list), ct: ct).ConfigureAwait(false);
    }

    async Task OnSelectServerAsync(NetConnection conn, string? account, PacketEnvelope envelope, CancellationToken ct)
    {
        RequireHello(conn);
        if (account == null)
        {
            await RejectAsync(conn, "auth_required", "Login required.", ct, account).ConfigureAwait(false);
            return;
        }

        var req = NetCodec.DecodeSelectServer(envelope.Payload);
        SelectServerResultMsg result;
        if (!_catalog.TryGet(req.ServerId, out _))
        {
            result = new SelectServerResultMsg
            {
                Ok = false,
                Code = "unknown_server",
                Message = $"Game server {req.ServerId} is not in the catalog.",
                ServerId = req.ServerId
            };
        }
        else if (!_service.TrySetLastServerId(account, req.ServerId))
        {
            result = new SelectServerResultMsg
            {
                Ok = false,
                Code = "server_select_failed",
                Message = "Could not store the server choice.",
                ServerId = req.ServerId
            };
        }
        else
        {
            conn.LoginSelectedServerId = req.ServerId;
            result = new SelectServerResultMsg { Ok = true, Code = "", Message = "", ServerId = req.ServerId };
        }

        await conn.SendAsync(
            NetOpcode.SelectServerResult,
            NetCodec.EncodeSelectServerResult(result),
            envelope.RequestSequence,
            ct).ConfigureAwait(false);
    }

    async Task<bool> EnsureServerChosenAsync(NetConnection conn, string? account, CancellationToken ct)
    {
        if (ServerChosen(conn))
            return true;
        await RejectAsync(conn, "server_required", "Select a game server before continuing.", ct, account)
            .ConfigureAwait(false);
        return false;
    }
}
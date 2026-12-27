using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// Action use / auto soul shot / shortcut opcodes extracted from <see cref="NetZoneServer"/> (B2b / #353).
/// </summary>
public sealed class ShortcutActionPacketHandler
{
    readonly ZoneWorld _world;
    readonly Func<NetConnection, string, string, CancellationToken, Task> _reject;

    public ShortcutActionPacketHandler(
        ZoneWorld world,
        Func<NetConnection, string, string, CancellationToken, Task> reject)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _reject = reject ?? throw new ArgumentNullException(nameof(reject));
    }

    public async Task OnActionUseAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        var use = NetCodec.DecodeActionUse(envelope.Payload);
        if (SummonActionTable.TryGet(use.ActionId, out _))
        {
            string? summonError = await _world.ExecuteAsync(
                zoneSession,
                new SummonActionUseCommand(use.ActionId, use.CtrlPressed, use.ShiftPressed),
                ct).ConfigureAwait(false);
            if (summonError != null)
                await _reject(conn, summonError, "Action failed.", ct).ConfigureAwait(false);
            return;
        }

        // Net renders sit/stand (ChangeWaitType), the walk/run toggle (ChangeMoveType),
        // next-target (MyTargetSelected), panel Attack (AttackRequest) and the three social
        // gestures (SocialAction). Summon RequestActionUse ids, including specials, route above.
        if (use.ActionId is not (ActionProtocol.SitStand or ActionProtocol.WalkRun
            or ActionProtocol.Attack or ActionProtocol.NextTarget or ActionProtocol.RideMount)
            && !ActionProtocol.IsPanelSocial(use.ActionId))
        {
            await _reject(conn, ActionProtocol.Unsupported, $"action {use.ActionId} not on Net yet", ct).ConfigureAwait(false);
            return;
        }

        string? actionError = await _world.ExecuteAsync(
            zoneSession,
            new CharacterActionCommand(use.ActionId, 0),
            ct).ConfigureAwait(false);
        if (actionError != null)
            await _reject(conn, actionError, "Action failed.", ct).ConfigureAwait(false);
    }

    public async Task OnAutoSoulShotAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        var auto = NetCodec.DecodeAutoSoulShot(envelope.Payload);
        string? autoError = await _world.ExecuteAsync(
            zoneSession,
            new AutoSoulShotCommand(auto.ItemId, auto.Enabled),
            ct).ConfigureAwait(false);
        if (autoError != null)
            await _reject(conn, autoError, "Auto shot failed.", ct).ConfigureAwait(false);
    }

    public async Task OnShortCutRegAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        var reg = NetCodec.DecodeShortCut(envelope.Payload);
        var regReply = await _world.OnSimulationAsync(zoneSession, "shortcut-register",
            () => _world.RegisterShortcut(zoneSession, reg.Type, reg.Slot, reg.Id, reg.Level), ct).ConfigureAwait(false);
        await SendShortcutReplyAsync(conn, regReply, envelope.RequestSequence, ct).ConfigureAwait(false);
    }

    public async Task OnShortCutDelAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        var del = NetCodec.DecodeShortCutDel(envelope.Payload);
        var delReply = await _world.OnSimulationAsync(zoneSession, "shortcut-delete",
            () => _world.DeleteShortcut(zoneSession, del.Slot), ct).ConfigureAwait(false);
        await SendShortcutReplyAsync(conn, delReply, envelope.RequestSequence, ct).ConfigureAwait(false);
    }

    public async Task OnMakeMacroAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        var net = NetCodec.DecodeMakeMacro(envelope.Payload);
        var request = new MakeMacroMsg
        {
            Id = net.Id,
            Name = net.Name ?? "",
            Descr = net.Descr ?? "",
            Acronym = net.Acronym ?? "",
            Icon = net.Icon,
            Commands = (net.Commands ?? []).Select(c => new MacroCmdMsg
            {
                Entry = c.Entry,
                Type = c.Type,
                D1 = c.D1,
                D2 = c.D2,
                Cmd = c.Cmd ?? ""
            }).ToArray()
        };
        string? error = await _world.TryMakeMacroAsync(zoneSession, request, ct).ConfigureAwait(false);
        if (error != null)
            await _reject(conn, error, "Make macro failed.", ct).ConfigureAwait(false);
    }

    public async Task OnDeleteMacroAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        var del = NetCodec.DecodeDeleteMacro(envelope.Payload);
        string? error = await _world.TryDeleteMacroAsync(zoneSession, del.Id, ct).ConfigureAwait(false);
        if (error != null)
            await _reject(conn, error, "Delete macro failed.", ct).ConfigureAwait(false);
    }

    static async Task SendShortcutReplyAsync(NetConnection conn, ZoneWorld.ShortcutReply reply, uint sequence, CancellationToken ct)
    {
        if (reply.Register != null)
            await conn.SendAsync(NetOpcode.ShortCutRegister, NetCodec.EncodeShortCut(ToNet(reply.Register)), sequence, ct).ConfigureAwait(false);
        else if (reply.DeleteSlot is int slot)
            await conn.SendAsync(NetOpcode.ShortCutDelete, NetCodec.EncodeShortCutDel(new ShortCutDelNetMsg { Slot = slot }), sequence, ct).ConfigureAwait(false);
        if (reply.Error != null)
            ZoneLog.Info($"shortcut rejected: {reply.Error}");
    }

    internal static ShortCutNetMsg ToNet(ShortCutMsg cut) =>
        new() { Type = cut.Type, Slot = cut.Slot, Id = cut.Id, Level = cut.Level };
}

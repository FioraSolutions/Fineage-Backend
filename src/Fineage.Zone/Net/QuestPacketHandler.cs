using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// Quest opcode group extracted from <see cref="NetZoneServer"/> (B2b / #353).
/// </summary>
public sealed class QuestPacketHandler
{
    readonly ZoneWorld _world;
    readonly Func<NetConnection, string, string, CancellationToken, Task> _reject;

    public QuestPacketHandler(
        ZoneWorld world,
        Func<NetConnection, string, string, CancellationToken, Task> reject)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _reject = reject ?? throw new ArgumentNullException(nameof(reject));
    }

    public async Task OnListAsync(NetConnection conn, ZoneSession zoneSession, CancellationToken ct)
    {
        RequireHello(conn);
        if (!zoneSession.Bound || !zoneSession.InWorld)
        {
            await _reject(conn, "not_in_world", "Enter world first.", ct).ConfigureAwait(false);
            return;
        }

        string? error = await _world.ExecuteAsync(zoneSession, new QuestListCommand(), ct).ConfigureAwait(false);
        if (error != null)
            await _reject(conn, error, "Quest list failed.", ct).ConfigureAwait(false);
    }

    public async Task OnAbortAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        RequireHello(conn);
        if (!zoneSession.Bound || !zoneSession.InWorld)
        {
            await _reject(conn, "not_in_world", "Enter world first.", ct).ConfigureAwait(false);
            return;
        }

        var abort = NetCodec.DecodeRequestQuestAbort(envelope.Payload);
        string? error = await _world.ExecuteAsync(zoneSession, new QuestAbortCommand(abort.QuestId), ct).ConfigureAwait(false);
        if (error != null)
            await _reject(conn, error, "Quest abort failed.", ct).ConfigureAwait(false);
    }

    /// <summary>Mobius RequestTutorialLinkHtml / PassCmdToServer / QuestionMark / ClientEvent.</summary>
    public async Task OnTutorialAsync(
        NetConnection conn,
        ZoneSession zoneSession,
        PacketEnvelope envelope,
        CancellationToken ct)
    {
        RequireHello(conn);
        if (!zoneSession.Bound || !zoneSession.InWorld)
        {
            await _reject(conn, "not_in_world", "Enter world first.", ct).ConfigureAwait(false);
            return;
        }

        ushort opcode = envelope.Opcode;
        bool text = opcode is NetOpcode.RequestTutorialLinkHtml or NetOpcode.RequestTutorialPassCmdToServer;
        var command = text
            ? new TutorialRequestCommand(opcode, NetCodec.DecodeRequestTutorialText(envelope.Payload).Text, 0)
            : new TutorialRequestCommand(opcode, null, NetCodec.DecodeRequestTutorialNumber(envelope.Payload).Number);
        string? error = await _world.ExecuteAsync(zoneSession, command, ct).ConfigureAwait(false);
        if (error != null)
            await _reject(conn, error, "Tutorial request failed.", ct).ConfigureAwait(false);
    }

    static void RequireHello(NetConnection conn)
    {
        if (!conn.HelloCompleted)
            throw new InvalidOperationException("hello_required");
    }
}

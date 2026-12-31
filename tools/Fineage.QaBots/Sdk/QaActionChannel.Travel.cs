using Fineage.LoadTest.Travel;
using Fineage.Net.Contract;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    const int GatekeeperTalkRange = 250;
    const int GatekeeperArrivalTolerance = 400;

    /// <summary>
    /// Walk to a gatekeeper, open dialog, pay fee, and verify arrival at the catalog destination.
    /// </summary>
    public async Task<QaActionResult> GatekeeperTravelAsync(
        int gatekeeperNpcTemplateId,
        string teleportList,
        int destinationId,
        TeleportDestination expected,
        int expectedAdenaFee,
        TimeSpan budget,
        CancellationToken ct)
    {
        long adenaBefore = _bot.Bag.Adena;
        var before = QaWorldProjector.Project(_bot);
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryResolveNpc(gatekeeperNpcTemplateId, GatekeeperTalkRange, out int npcObjectId, out int dist))
                return new QaActionResult.Timeout($"gatekeeper template {gatekeeperNpcTemplateId} not in range");

            if (dist > GatekeeperTalkRange - 20)
            {
                if (_bot.ObservationLog.TryGetEntityPosition(npcObjectId, out int nx, out int ny, out int nz))
                {
                    var move = await MoveToAsync(nx, ny, nz, TimeSpan.FromSeconds(Math.Min(12, (deadline - DateTimeOffset.UtcNow).TotalSeconds)), ct);
                    if (move is QaActionResult.Refused)
                        return move;
                }

                continue;
            }

            int talkFrame = _bot.ObservationLog.FrameCount;
            int htmlBefore = _bot.ObservationLog.NpcHtmlRevision(npcObjectId);
            TrackPending("gatekeeper_talk", budget, $"npc={gatekeeperNpcTemplateId}");
            await _bot.SendZoneAsync(
                NetOpcode.NpcTalk,
                NetCodec.EncodeNpcTalk(new NpcTalkNetMsg { NpcObjectId = npcObjectId }),
                ct);

            var page = await WaitForNpcPageAsync(npcObjectId, talkFrame, htmlBefore, questId: 0, null, null, TimeSpan.FromSeconds(12), ct);
            if (page is not QaActionResult.Ok)
                return page;

            string bypass = $"teleport {teleportList} {destinationId}";
            int bypassFrame = _bot.ObservationLog.FrameCount;
            await _bot.BypassAsync(npcObjectId, bypass, ct);

            var arrived = await WaitUntilAsync(
                TimeSpan.FromSeconds(Math.Min(20, (deadline - DateTimeOffset.UtcNow).TotalSeconds)),
                ct,
                () =>
                {
                    if (_bot.ObservationLog.ContainsRejectAfter(bypassFrame, out string? code))
                        return new QaActionResult.Refused(code ?? "reject", "gatekeeper teleport rejected");
                    var now = QaWorldProjector.Project(_bot);
                    if (GatekeeperDirectory.Within(now.X, now.Y, expected.X, expected.Y, GatekeeperArrivalTolerance))
                    {
                        long adenaAfter = _bot.Bag.Adena;
                        long spent = adenaBefore - adenaAfter;
                        if (adenaAfter > adenaBefore)
                            return new QaActionResult.Refused("adena_increased", "unexpected adena gain after gatekeeper fee");
                        if (expectedAdenaFee >= 0 && spent != expectedAdenaFee)
                        {
                            return new QaActionResult.Refused(
                                "teleport_fee_not_deducted",
                                $"expected adena fee {expectedAdenaFee}, observed spend {spent}");
                        }

                        return new QaActionResult.Ok(
                            $"arrived at {expected.Name} adena {adenaBefore}->{adenaAfter} (fee {spent})");
                    }

                    return null;
                },
                $"no teleport to {expected.Name} ({expected.X},{expected.Y})");

            if (arrived is QaActionResult.Ok && Distance(before.X, before.Y, expected.X, expected.Y) > GatekeeperArrivalTolerance * 2)
                return arrived;
            if (arrived is not QaActionResult.Ok)
                return arrived;
            return arrived;
        }

        return new QaActionResult.Timeout("gatekeeper travel exceeded budget");
    }
}
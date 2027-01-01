using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Sdk;

public sealed partial class QaActionChannel
{
    /// <summary>NpcTalk for first-talk script hooks (tutorial helpers / guides) that may not expose quest links.</summary>
    public async Task<QaActionResult> NpcFirstTalkAsync(
        int npcTemplateId,
        int? watchItemId,
        TimeSpan budget,
        CancellationToken ct)
    {
        const int talkRange = 250;
        if (!await MoveNpcIntoTalkRangeAsync(npcTemplateId, talkRange, budget, ct))
            return new QaActionResult.Timeout($"npc template {npcTemplateId} not in range");

        if (!TryResolveNpc(npcTemplateId, talkRange, out int resolvedNpc, out _))
            return new QaActionResult.Timeout($"npc template {npcTemplateId} not in range");

        int bagBefore = watchItemId is int itemId ? CountBagItem(itemId) : 0;
        int talkFrame = _bot.ObservationLog.FrameCount;
        int htmlBefore = _bot.ObservationLog.NpcHtmlRevision(resolvedNpc);
        TrackPending("talk", budget, $"npc={npcTemplateId} first_talk");
        Trace.Record("out", nameof(NetOpcode.NpcTalk), $"npc={resolvedNpc}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.NpcTalk,
            NetCodec.EncodeNpcTalk(new NpcTalkNetMsg { NpcObjectId = resolvedNpc }),
            ct);

        return await WaitForNpcEffectAsync(
            resolvedNpc,
            talkFrame,
            htmlBefore,
            watchItemId,
            bagBefore,
            budget,
            ct,
            "first talk");
    }

    public async Task<QaActionResult> NpcBypassAsync(
        int npcTemplateId,
        string bypassCommand,
        int? watchItemId,
        TimeSpan budget,
        CancellationToken ct)
    {
        const int talkRange = 250;
        if (!await MoveNpcIntoTalkRangeAsync(npcTemplateId, talkRange, budget, ct))
            return new QaActionResult.Timeout($"npc template {npcTemplateId} not in range");

        if (!TryResolveNpc(npcTemplateId, talkRange, out int resolvedNpc, out _))
            return new QaActionResult.Timeout($"npc template {npcTemplateId} not in range");

        int bagBefore = watchItemId is int itemId ? CountBagItem(itemId) : 0;
        int bypassFrame = _bot.ObservationLog.FrameCount;
        int htmlBefore = _bot.ObservationLog.NpcHtmlRevision(resolvedNpc);
        TrackPending("bypass", budget, bypassCommand);
        Trace.Record("out", nameof(NetOpcode.BypassRequest), bypassCommand, DateTimeOffset.UtcNow);
        await _bot.BypassAsync(resolvedNpc, bypassCommand, ct);

        return await WaitForNpcEffectAsync(
            resolvedNpc,
            bypassFrame,
            htmlBefore,
            watchItemId,
            bagBefore,
            budget,
            ct,
            "bypass");
    }

    async Task<bool> MoveNpcIntoTalkRangeAsync(int npcTemplateId, int talkRange, TimeSpan budget, CancellationToken ct)
    {
        const int sightRange = 3500;
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        int idleWithoutTarget = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (TryResolveNpc(npcTemplateId, talkRange, out int npcObjectId, out int dist))
            {
                idleWithoutTarget = 0;
                if (dist <= talkRange - 20)
                    return true;
                if (_bot.ObservationLog.TryGetEntityPosition(npcObjectId, out int nx, out int ny, out int nz))
                {
                    var move = await MoveToAsync(
                        nx,
                        ny,
                        nz,
                        TimeSpan.FromSeconds(Math.Min(8, (deadline - DateTimeOffset.UtcNow).TotalSeconds)),
                        ct);
                    if (move is QaActionResult.Refused)
                        return false;
                }

                continue;
            }

            if (TryResolveNpc(npcTemplateId, sightRange, out npcObjectId, out dist)
                && _bot.ObservationLog.TryGetEntityPosition(npcObjectId, out int fx, out int fy, out int fz))
            {
                idleWithoutTarget = 0;
                await Motors.MoveToAsync(fx, fy, fz, ct);
                continue;
            }

            if (QaNpcAnchorCatalog.TryGet(npcTemplateId, out int ax, out int ay, out int az))
            {
                idleWithoutTarget = 0;
                await Motors.MoveToAsync(ax, ay, az, ct);
                continue;
            }

            idleWithoutTarget++;
            if (idleWithoutTarget > 20)
                return false;

            await Task.Delay(100, ct);
        }

        return TryResolveNpc(npcTemplateId, talkRange, out _, out _);
    }

    async Task<QaActionResult> WaitForNpcEffectAsync(
        int npcObjectId,
        int afterFrame,
        int htmlRevisionBefore,
        int? watchItemId,
        int bagCountBefore,
        TimeSpan budget,
        CancellationToken ct,
        string phase)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_bot.Stats.Disconnected)
                return new QaActionResult.Refused("disconnect", "zone session closed");
            if (_bot.ObservationLog.ContainsRejectAfter(afterFrame, out string? code))
                return new QaActionResult.Refused(code ?? "reject", $"npc {phase} rejected");
            if (_bot.ObservationLog.NpcHtmlRevision(npcObjectId) > htmlRevisionBefore &&
                _bot.ObservationLog.TryGetNpcHtml(npcObjectId, out _))
                return new QaActionResult.Ok($"NpcHtml after {phase}");
            if (watchItemId is int item && CountBagItem(item) > bagCountBefore)
                return new QaActionResult.Ok($"item {item} gained after {phase}");
            if (watchItemId is null &&
                _bot.ObservationLog.NpcHtmlRevision(npcObjectId) > htmlRevisionBefore)
                return new QaActionResult.Ok($"npc revision after {phase}");
            await Task.Delay(50, ct);
        }

        if (watchItemId is int watched && CountBagItem(watched) > bagCountBefore)
            return new QaActionResult.Ok($"item {watched} gained after {phase} (late)");
        return new QaActionResult.Timeout($"no npc effect after {phase}");
    }

    int CountBagItem(int itemId)
    {
        var snap = QaWorldProjector.Project(_bot);
        return snap.Inventory.Bag.Concat(snap.Inventory.Equipped)
            .Where(e => e.ItemId == itemId)
            .Sum(e => e.Count);
    }
}
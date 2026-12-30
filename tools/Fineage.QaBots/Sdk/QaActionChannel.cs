using Fineage.LoadTest.Bot;
using Fineage.Net.Contract;

namespace Fineage.QaBots.Sdk;

public sealed class QaActionChannel : IQaActionChannel
{
    readonly FineageBotClient _bot;
    readonly List<QaPendingCommand> _pending = [];

    public QaActionChannel(FineageBotClient bot, QaTraceRingBuffer trace)
    {
        _bot = bot;
        Trace = trace;
    }

    public int BotId => _bot.BotId;
    public QaTraceRingBuffer Trace { get; }
    public IReadOnlyList<QaPendingCommand> PendingCommands => _pending;

    public Task<QaWorldSnapshot> ObserveAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(QaWorldProjector.Project(_bot));
    }

    public async Task<QaActionResult> MoveToAsync(int x, int y, int z, TimeSpan budget, CancellationToken ct)
    {
        var before = QaWorldProjector.Project(_bot);
        TrackPending("move", budget, $"{x},{y},{z}");
        Trace.Record("out", nameof(NetOpcode.MoveInput), $"dest={x},{y},{z}", DateTimeOffset.UtcNow);
        await _bot.SendTrackedZoneAsync(
            NetOpcode.MoveInput,
            NetCodec.EncodeMoveInput(new MoveInputMsg { DestX = x, DestY = y, DestZ = z }),
            ct);
        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                var now = QaWorldProjector.Project(_bot);
                if (Distance(now.X, now.Y, x, y) <= 180)
                    return new QaActionResult.Ok("within 180 world units of destination");
                if (Distance(now.X, now.Y, before.X, before.Y) >= 40)
                    return new QaActionResult.Ok("position advanced toward waypoint");
                if (_bot.ObservationLog.ContainsRejectAfter(0, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "move rejected");
                return null;
            },
            "move did not advance position");
    }

    public async Task<QaActionResult> AttackAsync(int targetObjectId, TimeSpan budget, CancellationToken ct)
    {
        TrackPending("attack", budget, $"target={targetObjectId}");
        Trace.Record("out", nameof(NetOpcode.AttackRequest), $"target={targetObjectId}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.SelectTarget,
            NetCodec.EncodeSelectTarget(new SelectTargetNetMsg { TargetObjectId = targetObjectId }),
            ct);
        await _bot.SendTrackedZoneAsync(
            NetOpcode.AttackRequest,
            NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = targetObjectId }),
            ct,
            targetObjectId);
        int killsBefore = _bot.ObservationLog.Tracker.KillsBySelf;
        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                if (_bot.ObservationLog.Tracker.KillsBySelf > killsBefore)
                    return new QaActionResult.Ok("kill observed");
                if (!_bot.ObservationLog.Tracker.HasPending(NetOpcode.AttackRequest, DateTimeOffset.UtcNow))
                    return new QaActionResult.Ok("attack fanout observed");
                if (_bot.ObservationLog.ContainsRejectAfter(0, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "attack rejected");
                return null;
            },
            "no AttackState or kill observed");
    }

    public async Task<QaActionResult> PickupAsync(int groundObjectId, TimeSpan budget, CancellationToken ct)
    {
        long adenaBefore = _bot.Bag.Adena;
        int itemsBefore = _bot.Bag.Items.Count;
        TrackPending("pickup", budget, $"ground={groundObjectId}");
        Trace.Record("out", nameof(NetOpcode.PickupRequest), $"ground={groundObjectId}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.PickupRequest,
            NetCodec.EncodePickupRequest(new PickupRequestNetMsg { GroundObjectId = groundObjectId }),
            ct);
        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                if (_bot.Bag.Adena > adenaBefore || _bot.Bag.Items.Count > itemsBefore)
                    return new QaActionResult.Ok("inventory grew after pickup");
                if (_bot.ObservationLog.ContainsRejectAfter(0, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "pickup rejected");
                return null;
            },
            "inventory did not change after pickup");
    }

    public async Task<QaActionResult> UseItemAsync(int inventoryObjectId, TimeSpan budget, CancellationToken ct)
    {
        var before = QaWorldProjector.Project(_bot);
        int equippedBefore = before.Inventory.Equipped.Count;
        TrackPending("use_item", budget, $"object={inventoryObjectId}");
        Trace.Record("out", nameof(NetOpcode.UseItem), $"object={inventoryObjectId}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.UseItem,
            NetCodec.EncodeUseItem(new UseItemNetMsg { ObjectId = inventoryObjectId }),
            ct);
        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                var now = QaWorldProjector.Project(_bot);
                if (now.Inventory.Equipped.Count > equippedBefore)
                    return new QaActionResult.Ok("equipped slot count increased");
                if (EquippedSignature(now) != EquippedSignature(before))
                    return new QaActionResult.Ok("paperdoll changed");
                if (_bot.ObservationLog.ContainsRejectAfter(0, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "use_item rejected");
                return null;
            },
            "paperdoll did not change after UseItem");
    }

    public async Task<QaActionResult> SitRestAsync(TimeSpan budget, CancellationToken ct)
    {
        TrackPending("rest", budget, "sit");
        Trace.Record("out", nameof(NetOpcode.RequestActionUse), "action=sit", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.RequestActionUse,
            NetCodec.EncodeActionUse(new ActionUseNetMsg { ActionId = 0 }),
            ct);
        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                if (_bot.ObservationLog.ContainsOpcodeAfter(0, NetOpcode.SocialAction))
                    return new QaActionResult.Ok("social action observed");
                return null;
            },
            "rest did not observe sit feedback");
    }

    public async Task<QaActionResult> RelogAsync(TimeSpan budget, CancellationToken ct)
    {
        var before = QaWorldProjector.Project(_bot);
        int frameBefore = _bot.ObservationLog.FrameCount;
        TrackPending("relog", budget, "");
        Trace.Record("out", "Relog", "session restart", DateTimeOffset.UtcNow);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(budget);
        try
        {
            await _bot.RelogAsync(linked.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new QaActionResult.Timeout("relog handshake exceeded budget");
        }
        catch (TimeoutException ex)
        {
            return new QaActionResult.Timeout(ex.Message);
        }

        return await WaitUntilAsync(
            TimeSpan.FromSeconds(Math.Min(15, budget.TotalSeconds)),
            ct,
            () =>
            {
                if (_bot.ObservationLog.FrameCount > frameBefore && _bot.SelfObjectId != 0)
                {
                    var after = QaWorldProjector.Project(_bot);
                    if (after.Level == before.Level)
                        return new QaActionResult.Ok("relog completed");
                }

                return null;
            },
            "enter world after relog not observed");
    }

    static string EquippedSignature(QaWorldSnapshot s) =>
        string.Join("|", s.Inventory.Equipped.OrderBy(e => e.EquippedSlot).Select(e => $"{e.EquippedSlot}:{e.ItemId}"));

    void TrackPending(string name, TimeSpan budget, string detail)
    {
        _pending.RemoveAll(p => DateTimeOffset.UtcNow - p.SentAt > p.Budget);
        _pending.Add(new QaPendingCommand(name, DateTimeOffset.UtcNow, budget, detail));
    }

    static async Task<QaActionResult> WaitUntilAsync(
        TimeSpan budget,
        CancellationToken ct,
        Func<QaActionResult?> tryComplete,
        string timeoutDetail)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (tryComplete() is { } done)
                return done;
            await Task.Delay(100, ct);
        }

        return new QaActionResult.Timeout(timeoutDetail);
    }

    static int Distance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }
}
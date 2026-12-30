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
        const int arrivalRadius = 200;
        const int minProgress = 35;
        const int maxHop = 180;

        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var now = QaWorldProjector.Project(_bot);
            if (Distance(now.X, now.Y, x, y) <= arrivalRadius)
                return new QaActionResult.Ok("within arrival radius of destination");

            if (_bot.ObservationLog.ContainsRejectAfter(0, out string? reject))
                return new QaActionResult.Refused(reject ?? "reject", "move rejected");

            (int hopX, int hopY) = HopToward(now.X, now.Y, x, y, maxHop);
            int hopZ = HopZ(now.Z, z);

            TrackPending("move", budget, $"{hopX},{hopY},{hopZ}->{x},{y},{z}");
            Trace.Record("out", nameof(NetOpcode.MoveInput), $"hop={hopX},{hopY},{hopZ}", DateTimeOffset.UtcNow);
            var before = QaWorldProjector.Project(_bot);
            await _bot.SendTrackedZoneAsync(
                NetOpcode.MoveInput,
                NetCodec.EncodeMoveInput(new MoveInputMsg { DestX = hopX, DestY = hopY, DestZ = hopZ }),
                ct);

            DateTimeOffset hopDeadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(2.5);
            if (hopDeadline > deadline)
                hopDeadline = deadline;

            while (DateTimeOffset.UtcNow < hopDeadline)
            {
                ct.ThrowIfCancellationRequested();
                now = QaWorldProjector.Project(_bot);
                if (Distance(now.X, now.Y, x, y) <= arrivalRadius)
                    return new QaActionResult.Ok("within arrival radius of destination");
                if (Distance(now.X, now.Y, before.X, before.Y) >= minProgress)
                    break;
                if (_bot.ObservationLog.ContainsRejectAfter(0, out reject))
                    return new QaActionResult.Refused(reject ?? "reject", "move rejected");
                await Task.Delay(100, ct);
            }
        }

        var final = QaWorldProjector.Project(_bot);
        if (Distance(final.X, final.Y, x, y) <= arrivalRadius)
            return new QaActionResult.Ok("within arrival radius of destination");
        return new QaActionResult.Timeout("move did not advance position");
    }

    static (int x, int y) HopToward(int fromX, int fromY, int toX, int toY, int maxHop)
    {
        long dx = toX - fromX;
        long dy = toY - fromY;
        long dist = (long)Math.Sqrt(dx * dx + dy * dy);
        if (dist <= maxHop)
            return (toX, toY);
        double scale = maxHop / (double)dist;
        return (fromX + (int)(dx * scale), fromY + (int)(dy * scale));
    }

    static int HopZ(int fromZ, int toZ) =>
        Math.Abs(toZ - fromZ) <= 64 ? toZ : fromZ;

    public Task<QaActionResult> AttackAsync(int targetObjectId, TimeSpan budget, CancellationToken ct) =>
        AttackCoreAsync(targetObjectId, budget, ct, completeOnAttackFanout: true);

    public Task<QaActionResult> AttackUntilKillAsync(int targetObjectId, TimeSpan budget, CancellationToken ct) =>
        AttackCoreAsync(targetObjectId, budget, ct, completeOnAttackFanout: false);

    async Task<QaActionResult> AttackCoreAsync(
        int targetObjectId,
        TimeSpan budget,
        CancellationToken ct,
        bool completeOnAttackFanout)
    {
        if (_bot.Stats.Disconnected)
            return new QaActionResult.Refused("disconnect", "zone session closed");

        TrackPending("attack", budget, $"target={targetObjectId}");
        Trace.Record("out", nameof(NetOpcode.SelectTarget), $"target={targetObjectId}", DateTimeOffset.UtcNow);
        await _bot.SendZoneAsync(
            NetOpcode.SelectTarget,
            NetCodec.EncodeSelectTarget(new SelectTargetNetMsg { TargetObjectId = targetObjectId }),
            ct);
        Trace.Record("out", nameof(NetOpcode.AttackRequest), $"target={targetObjectId}", DateTimeOffset.UtcNow);
        await _bot.SendTrackedZoneAsync(
            NetOpcode.AttackRequest,
            NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = targetObjectId }),
            ct,
            targetObjectId);
        int killsBefore = _bot.ObservationLog.Tracker.KillsBySelf;
        int mark = _bot.ObservationLog.FrameCount;
        return await WaitUntilAsync(
            budget,
            ct,
            () =>
            {
                if (_bot.Stats.Disconnected)
                    return new QaActionResult.Refused("disconnect", "zone session closed");
                if (_bot.ObservationLog.Tracker.KillsBySelf > killsBefore)
                    return new QaActionResult.Ok("kill observed");
                if (completeOnAttackFanout
                    && !_bot.ObservationLog.Tracker.HasPending(NetOpcode.AttackRequest, DateTimeOffset.UtcNow))
                {
                    return new QaActionResult.Ok("attack fanout observed");
                }

                if (_bot.ObservationLog.ContainsRejectAfter(mark, out string? code))
                    return new QaActionResult.Refused(code ?? "reject", "attack rejected");
                return null;
            },
            completeOnAttackFanout ? "no AttackState or kill observed" : "no kill observed");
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
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        QaActionResult? lastRefused = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan slice = deadline - DateTimeOffset.UtcNow;
            if (slice > TimeSpan.FromSeconds(4))
                slice = TimeSpan.FromSeconds(4);

            int mark = _bot.ObservationLog.FrameCount;
            Trace.Record("out", nameof(NetOpcode.RequestActionUse), "action=sit", DateTimeOffset.UtcNow);
            await _bot.SendZoneAsync(
                NetOpcode.RequestActionUse,
                NetCodec.EncodeActionUse(new ActionUseNetMsg { ActionId = 0 }),
                ct);

            var sliceResult = await WaitUntilAsync(
                slice,
                ct,
                () =>
                {
                    if (_bot.ObservationLog.ContainsOpcodeAfter(mark, NetOpcode.ChangeWaitType))
                        return new QaActionResult.Ok("sit ChangeWaitType observed");
                    if (_bot.ObservationLog.ContainsOpcodeAfter(mark, NetOpcode.SocialAction))
                        return new QaActionResult.Ok("social action observed");
                    if (_bot.ObservationLog.ContainsRejectAfter(mark, out string? code))
                        return new QaActionResult.Refused(code ?? "reject", "sit rejected");
                    return null;
                },
                "sit slice");

            if (sliceResult is QaActionResult.Ok)
            {
                _pending.RemoveAll(p => p.Name == "rest");
                return sliceResult;
            }

            if (sliceResult is QaActionResult.Refused(var rCode, var detail))
            {
                lastRefused = sliceResult;
                if (rCode == "action_blocked")
                {
                    await Task.Delay(750, ct);
                    continue;
                }

                return sliceResult;
            }
        }

        _pending.RemoveAll(p => p.Name == "rest");
        return lastRefused ?? new QaActionResult.Timeout("rest did not observe sit feedback");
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
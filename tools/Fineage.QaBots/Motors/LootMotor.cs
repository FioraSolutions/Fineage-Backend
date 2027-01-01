using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Motors;

public sealed class LootMotor
{
    public const int LootRange = 400;
    public const int PickupEngageRange = 100;
    public const int MaxPickupAttemptsPerItem = 2;
    public static readonly TimeSpan MinPickupSpacing = QaPickupRequestPacer.MinSpacing;
    static readonly TimeSpan DropWaitBudget = TimeSpan.FromSeconds(8);

    readonly IMotorProtocol _protocol;
    readonly MoveToMotor? _move;

    public LootMotor(IMotorProtocol protocol, MoveToMotor? move = null)
    {
        _protocol = protocol;
        _move = move;
    }

    public async Task<int> LootOwnDropsAsync(CancellationToken ct)
    {
        DateTimeOffset deadline = _protocol.Time.GetUtcNow() + DropWaitBudget;
        int picked = 0;
        var attempts = new Dictionary<int, int>();
        var abandoned = new HashSet<int>();
        DateTimeOffset nextPickupAllowed = _protocol.Time.GetUtcNow();

        while (_protocol.Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<int> ground = _protocol.ListGroundLootInRange(LootRange);
            if (ground.Count == 0)
            {
                if (picked > 0)
                    return picked;
                await _protocol.DelayAsync(TimeSpan.FromMilliseconds(150), ct);
                continue;
            }

            if (ground.All(abandoned.Contains))
                return picked;

            bool progressed = false;
            foreach (int objectId in ground)
            {
                if (abandoned.Contains(objectId) || _protocol.IsGroundLootIgnored(objectId))
                    continue;

                int tryCount = attempts.GetValueOrDefault(objectId);
                if (tryCount >= MaxPickupAttemptsPerItem)
                {
                    abandoned.Add(objectId);
                    _protocol.IgnoreGroundLoot(objectId, QaGroundLootIgnore.StubbornLootIgnoreTtl);
                    continue;
                }

                if (_protocol.TryGetGroundItemPosition(objectId, out int gx, out int gy, out int gz))
                {
                    var self = _protocol.Observe();
                    int dist = MotorGeometry.Distance2d(self.X, self.Y, gx, gy);
                    if (dist > PickupEngageRange && tryCount == 0 && _move is not null)
                    {
                        var approach = await _move.RunAsync(gx, gy, gz, ct);
                        if (approach.Kind is MoveResultKind.Dead or MoveResultKind.Refused)
                        {
                            abandoned.Add(objectId);
                            _protocol.IgnoreGroundLoot(objectId, QaGroundLootIgnore.StubbornLootIgnoreTtl);
                            continue;
                        }
                    }
                }

                await WaitForPickupSlotAsync(nextPickupAllowed, ct);

                long adenaBefore = _protocol.Observe().Inventory.Adena;
                int itemsBefore = _protocol.Observe().Inventory.Bag.Count;
                int mark = _protocol.FrameCount;
                if (!await _protocol.SendPickupAsync(objectId, ct))
                {
                    abandoned.Add(objectId);
                    _protocol.IgnoreGroundLoot(objectId, QaGroundLootIgnore.StubbornLootIgnoreTtl);
                    continue;
                }

                nextPickupAllowed = _protocol.Time.GetUtcNow() + MinPickupSpacing;
                attempts[objectId] = tryCount + 1;
                progressed = true;

                bool success = await WaitForPickupResultAsync(mark, objectId, adenaBefore, itemsBefore, ct);
                if (success)
                {
                    _protocol.NotifyGroundLootPickupGain(objectId);
                    picked++;
                    abandoned.Add(objectId);
                    continue;
                }

                int? failGx = null, failGy = null, failGz = null;
                if (_protocol.TryGetGroundItemPosition(objectId, out int px, out int py, out int pz))
                {
                    failGx = px;
                    failGy = py;
                    failGz = pz;
                }

                _protocol.RecordPickupFailed(objectId, failGx, failGy, failGz);
                if (_protocol is BotMotorProtocol botProto && botProto.Bot.IsSessionPickupBlocked(objectId, _protocol.Time.GetUtcNow()))
                    botProto.NotifySessionPickupWireBlocked(objectId);
                int tries = attempts[objectId];
                if (_protocol.IsGroundLootIgnored(objectId)
                    || _protocol.ContainsRejectAfter(mark, out _)
                    || tries >= MaxPickupAttemptsPerItem)
                {
                    abandoned.Add(objectId);
                    _protocol.IgnoreGroundLoot(objectId, QaGroundLootIgnore.StubbornLootIgnoreTtl);
                }
            }

            if (!progressed)
            {
                await _protocol.DelayAsync(TimeSpan.FromMilliseconds(150), ct);
            }
        }

        foreach (var (objectId, tries) in attempts)
        {
            if (tries > 0 && !abandoned.Contains(objectId))
                _protocol.IgnoreGroundLoot(objectId, QaGroundLootIgnore.StubbornLootIgnoreTtl);
        }

        return picked;
    }

    async Task WaitForPickupSlotAsync(DateTimeOffset nextAllowed, CancellationToken ct)
    {
        while (_protocol.Time.GetUtcNow() < nextAllowed)
        {
            TimeSpan wait = nextAllowed - _protocol.Time.GetUtcNow();
            if (wait <= TimeSpan.Zero)
                break;
            await _protocol.DelayAsync(wait, ct);
        }
    }

    async Task<bool> WaitForPickupResultAsync(
        int mark,
        int groundObjectId,
        long adenaBefore,
        int itemsBefore,
        CancellationToken ct)
    {
        DateTimeOffset pickupDeadline = _protocol.Time.GetUtcNow() + QaGroundLootIgnore.PickupGainWaitBudget;
        while (_protocol.Time.GetUtcNow() < pickupDeadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_protocol.ObserveInventoryGrewSince(adenaBefore, itemsBefore))
                return true;
            if (_protocol.ContainsRejectAfter(mark, out _))
                return false;
            await _protocol.DelayAsync(TimeSpan.FromMilliseconds(100), ct);
        }

        if (_protocol.ObserveInventoryGrewSince(adenaBefore, itemsBefore))
            return true;

        if (!_protocol.IsGroundItemVisible(groundObjectId))
            _protocol.RecordPickupFailed(groundObjectId);

        return false;
    }
}
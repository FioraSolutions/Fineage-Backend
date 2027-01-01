namespace Fineage.QaBots.Motors;

public sealed class LootMotor
{
    public const int LootRange = 400;
    static readonly TimeSpan DropWaitBudget = TimeSpan.FromSeconds(2);

    readonly IMotorProtocol _protocol;

    public LootMotor(IMotorProtocol protocol) => _protocol = protocol;

    public async Task<bool> LootOwnDropsAsync(CancellationToken ct)
    {
        long adenaBefore = _protocol.Observe().Inventory.Adena;
        int itemsBefore = _protocol.Observe().Inventory.Bag.Count;
        DateTimeOffset deadline = _protocol.Time.GetUtcNow() + DropWaitBudget;

        while (_protocol.Time.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            int? ground = _protocol.PickNearestGroundLoot(LootRange);
            if (ground is null or <= 0)
            {
                if (_protocol.ObserveInventoryGrew(adenaBefore, itemsBefore))
                    return true;
                await _protocol.DelayAsync(TimeSpan.FromMilliseconds(150), ct);
                continue;
            }

            int mark = _protocol.FrameCount;
            await _protocol.SendPickupAsync(ground.Value, ct);
            DateTimeOffset pickupDeadline = _protocol.Time.GetUtcNow() + TimeSpan.FromSeconds(3);
            while (_protocol.Time.GetUtcNow() < pickupDeadline)
            {
                ct.ThrowIfCancellationRequested();
                if (_protocol.ObserveInventoryGrew(adenaBefore, itemsBefore))
                    return true;
                if (_protocol.ContainsRejectAfter(mark, out _))
                    break;
                await _protocol.DelayAsync(TimeSpan.FromMilliseconds(100), ct);
            }
        }

        return _protocol.ObserveInventoryGrew(adenaBefore, itemsBefore);
    }
}
namespace Fineage.QaBots.Motors;

public sealed class LootMotor
{
    public const int LootRange = 400;
    static readonly TimeSpan DropWaitBudget = TimeSpan.FromSeconds(2);

    readonly IMotorProtocol _protocol;

    public LootMotor(IMotorProtocol protocol) => _protocol = protocol;

    public async Task<int> LootOwnDropsAsync(CancellationToken ct)
    {
        long adenaBaseline = _protocol.Observe().Inventory.Adena;
        int itemsBaseline = _protocol.Observe().Inventory.Bag.Count;
        DateTimeOffset deadline = _protocol.Time.GetUtcNow() + DropWaitBudget;
        int picked = 0;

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

            foreach (int objectId in ground)
            {
                ct.ThrowIfCancellationRequested();
                long adenaBefore = _protocol.Observe().Inventory.Adena;
                int itemsBefore = _protocol.Observe().Inventory.Bag.Count;
                int mark = _protocol.FrameCount;
                await _protocol.SendPickupAsync(objectId, ct);
                DateTimeOffset pickupDeadline = _protocol.Time.GetUtcNow() + TimeSpan.FromSeconds(3);
                while (_protocol.Time.GetUtcNow() < pickupDeadline)
                {
                    ct.ThrowIfCancellationRequested();
                    if (_protocol.ObserveInventoryGrewSince(adenaBefore, itemsBefore))
                    {
                        picked++;
                        adenaBaseline = _protocol.Observe().Inventory.Adena;
                        itemsBaseline = _protocol.Observe().Inventory.Bag.Count;
                        break;
                    }

                    if (_protocol.ContainsRejectAfter(mark, out _))
                        break;
                    await _protocol.DelayAsync(TimeSpan.FromMilliseconds(100), ct);
                }
            }

            if (_protocol.ListGroundLootInRange(LootRange).Count == 0 &&
                _protocol.ObserveInventoryGrewSince(adenaBaseline, itemsBaseline))
                return Math.Max(picked, 1);
        }

        return picked;
    }
}
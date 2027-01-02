namespace Fineage.Game.AntiBot;

/// <summary>Detects multiple accounts on one subnet firing the same action kind inside a tight window.</summary>
sealed class BotSuspicionSyncTracker
{
    public const int WindowMilliseconds = 75;
    public const int RingCapacity = 256;

    readonly (long UnixMs, string SubnetKey, string Account, BotSuspicionActionKind Kind)[] _recent;
    int _head;
    int _count;

    public BotSuspicionSyncTracker()
    {
        _recent = new (long, string, string, BotSuspicionActionKind)[RingCapacity];
    }

    public void Record(string subnetKey, string account, BotSuspicionActionKind kind, long unixMs)
    {
        if (string.IsNullOrEmpty(subnetKey))
            return;

        _recent[_head] = (unixMs, subnetKey, account, kind);
        _head = (_head + 1) % _recent.Length;
        if (_count < _recent.Length)
            _count++;
    }

    /// <summary>Returns how many distinct accounts on the same subnet matched kind within the window ending at <paramref name="unixMs"/>.</summary>
    public int CountSyncedAccounts(string subnetKey, BotSuspicionActionKind kind, long unixMs)
    {
        if (string.IsNullOrEmpty(subnetKey))
            return 0;

        long minMs = unixMs - WindowMilliseconds;
        string? acc0 = null, acc1 = null, acc2 = null, acc3 = null;
        int seenCount = 0;
        for (int i = 0; i < _count; i++)
        {
            int index = (_head - _count + i + _recent.Length) % _recent.Length;
            var row = _recent[index];
            if (row.UnixMs < minMs || row.UnixMs > unixMs)
                continue;
            if (!string.Equals(row.SubnetKey, subnetKey, StringComparison.Ordinal))
                continue;
            if (row.Kind != kind)
                continue;
            if (string.Equals(acc0, row.Account, StringComparison.Ordinal)
                || string.Equals(acc1, row.Account, StringComparison.Ordinal)
                || string.Equals(acc2, row.Account, StringComparison.Ordinal)
                || string.Equals(acc3, row.Account, StringComparison.Ordinal))
                continue;
            switch (seenCount)
            {
                case 0: acc0 = row.Account; break;
                case 1: acc1 = row.Account; break;
                case 2: acc2 = row.Account; break;
                case 3: acc3 = row.Account; break;
                default: return 5;
            }

            seenCount++;
        }

        return seenCount;
    }
}
namespace Fineage.Game.AntiBot;

/// <summary>Recent mob spawn times for instant-reaction detection. Bounded, no allocations on record.</summary>
sealed class BotSuspicionMobSpawnIndex
{
    readonly int[] _objectIds;
    readonly long[] _spawnUnixMs;
    int _head;
    int _count;

    public BotSuspicionMobSpawnIndex(int capacity = 2048)
    {
        _objectIds = new int[capacity];
        _spawnUnixMs = new long[capacity];
    }

    public void RecordSpawn(int objectId, long unixMs)
    {
        _objectIds[_head] = objectId;
        _spawnUnixMs[_head] = unixMs;
        _head = (_head + 1) % _objectIds.Length;
        if (_count < _objectIds.Length)
            _count++;
    }

    public void Remove(int objectId)
    {
        for (int i = 0; i < _count; i++)
        {
            int index = (_head - _count + i + _objectIds.Length) % _objectIds.Length;
            if (_objectIds[index] == objectId)
            {
                _objectIds[index] = 0;
                _spawnUnixMs[index] = 0;
            }
        }
    }

    public bool TryGetSpawnUnixMs(int objectId, out long spawnUnixMs)
    {
        for (int i = _count - 1; i >= 0; i--)
        {
            int index = (_head - _count + i + _objectIds.Length) % _objectIds.Length;
            if (_objectIds[index] == objectId)
            {
                spawnUnixMs = _spawnUnixMs[index];
                return spawnUnixMs > 0;
            }
        }

        spawnUnixMs = 0;
        return false;
    }
}
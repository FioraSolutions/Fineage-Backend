namespace Fineage.QaBots.Sdk;

/// <summary>Cross-call cooldown for ground loot the bot cannot pick up (reject, not owner, cap attempts).</summary>
public sealed class QaGroundLootIgnore
{
    public static readonly TimeSpan DefaultIgnoreTtl = TimeSpan.FromSeconds(120);
    public static readonly TimeSpan StubbornLootIgnoreTtl = TimeSpan.FromMinutes(10);
    public const int MaxFailedPickupSendsBeforeBlacklist = 2;
    const int PositionBucketUnits = 32;

    readonly Dictionary<int, DateTimeOffset> _ignoreUntil = new();
    readonly Dictionary<long, DateTimeOffset> _ignorePositionUntil = new();
    readonly Dictionary<int, int> _pickupSendsWithoutGain = new();
    readonly object _gate = new();

    public void Ignore(int groundObjectId, TimeSpan ttl, TimeProvider time) =>
        Ignore(groundObjectId, ttl, time.GetUtcNow());

    public void Ignore(int groundObjectId, TimeSpan ttl, DateTimeOffset now)
    {
        if (groundObjectId <= 0)
            return;
        lock (_gate)
            _ignoreUntil[groundObjectId] = now + ttl;
    }

    public void IgnorePosition(int x, int y, int z, TimeProvider time, TimeSpan? ttl = null) =>
        IgnorePosition(x, y, z, time.GetUtcNow(), ttl);

    public void IgnorePosition(int x, int y, int z, DateTimeOffset now, TimeSpan? ttl = null)
    {
        lock (_gate)
            _ignorePositionUntil[PackPosition(x, y, z)] = now + (ttl ?? DefaultIgnoreTtl);
    }

    public void Clear(int groundObjectId)
    {
        lock (_gate)
        {
            _ignoreUntil.Remove(groundObjectId);
            _pickupSendsWithoutGain.Remove(groundObjectId);
        }
    }

    public static readonly TimeSpan PickupGainWaitBudget = TimeSpan.FromSeconds(3);

    public bool IsPickupBlocked(int groundObjectId, TimeProvider time) =>
        IsPickupBlocked(groundObjectId, time.GetUtcNow());

    public bool IsPickupBlocked(int groundObjectId, DateTimeOffset now)
    {
        lock (_gate)
            return IsPickupBlockedLocked(groundObjectId, now);
    }

    /// <summary>Mirror session wire gate / unlootable ground into app ignore (10 min stubborn).</summary>
    public void ApplySessionWireBlock(int groundObjectId, TimeProvider time, int? x = null, int? y = null, int? z = null) =>
        ApplySessionWireBlock(groundObjectId, time.GetUtcNow(), x, y, z);

    public void ApplySessionWireBlock(int groundObjectId, DateTimeOffset now, int? x = null, int? y = null, int? z = null)
    {
        if (groundObjectId <= 0)
            return;
        lock (_gate)
        {
            _pickupSendsWithoutGain[groundObjectId] = MaxFailedPickupSendsBeforeBlacklist;
            ApplyStubbornIgnoreLocked(groundObjectId, now, x, y, z);
        }
    }

    bool IsPickupBlockedLocked(int groundObjectId, DateTimeOffset now)
    {
        if (IsIgnoredLocked(groundObjectId, now))
            return true;
        return _pickupSendsWithoutGain.GetValueOrDefault(groundObjectId) >= MaxFailedPickupSendsBeforeBlacklist;
    }

    public bool TryRegisterPickupSend(
        int groundObjectId,
        TimeProvider time,
        out string blockReason,
        int? x = null,
        int? y = null,
        int? z = null) =>
        TryRegisterPickupSend(groundObjectId, time.GetUtcNow(), out blockReason, x, y, z);

    public bool TryRegisterPickupSend(
        int groundObjectId,
        DateTimeOffset now,
        out string blockReason,
        int? x = null,
        int? y = null,
        int? z = null)
    {
        blockReason = "";
        if (groundObjectId <= 0)
        {
            blockReason = "invalid ground object id";
            return false;
        }

        lock (_gate)
        {
            if (IsPickupBlockedLocked(groundObjectId, now))
            {
                blockReason = "ground loot pickup capped or ignored";
                return false;
            }

            int sends = _pickupSendsWithoutGain.GetValueOrDefault(groundObjectId) + 1;
            _pickupSendsWithoutGain[groundObjectId] = sends;
            if (sends >= MaxFailedPickupSendsBeforeBlacklist)
                ApplyStubbornIgnoreLocked(groundObjectId, now, x, y, z);
            return true;
        }
    }

    [Obsolete("Use TryRegisterPickupSend before writing PickupRequest to the wire.")]
    public void RecordPickupSent(int groundObjectId, TimeProvider time, int? x = null, int? y = null, int? z = null) =>
        _ = TryRegisterPickupSend(groundObjectId, time, out _, x, y, z);

    [Obsolete("Use TryRegisterPickupSend before writing PickupRequest to the wire.")]
    public void RecordPickupSent(int groundObjectId, DateTimeOffset now, int? x = null, int? y = null, int? z = null) =>
        _ = TryRegisterPickupSend(groundObjectId, now, out _, x, y, z);

    public void RecordPickupFailed(int groundObjectId, TimeProvider time, int? x = null, int? y = null, int? z = null) =>
        CompletePickupWithoutGain(groundObjectId, time, x, y, z);

    public void CompletePickupWithoutGain(int groundObjectId, TimeProvider time, int? x = null, int? y = null, int? z = null) =>
        CompletePickupWithoutGain(groundObjectId, time.GetUtcNow(), x, y, z);

    public void CompletePickupWithoutGain(int groundObjectId, DateTimeOffset now, int? x = null, int? y = null, int? z = null)
    {
        if (groundObjectId <= 0)
            return;
        lock (_gate)
        {
            if (_pickupSendsWithoutGain.GetValueOrDefault(groundObjectId) < MaxFailedPickupSendsBeforeBlacklist)
                return;
            ApplyStubbornIgnoreLocked(groundObjectId, now, x, y, z);
        }
    }

    void ApplyStubbornIgnoreLocked(int groundObjectId, DateTimeOffset now, int? x, int? y, int? z)
    {
        _ignoreUntil[groundObjectId] = now + StubbornLootIgnoreTtl;
        if (x is int gx && y is int gy && z is int gz)
            _ignorePositionUntil[PackPosition(gx, gy, gz)] = now + StubbornLootIgnoreTtl;
    }

    /// <summary>Clears app-level attempt bookkeeping only after verified inventory growth (not visibility).</summary>
    public void RecordPickupGain(int groundObjectId)
    {
        if (groundObjectId <= 0)
            return;
        lock (_gate)
        {
            _pickupSendsWithoutGain.Remove(groundObjectId);
            _ignoreUntil.Remove(groundObjectId);
        }
    }

    public int PickupSendCount(int groundObjectId)
    {
        lock (_gate)
            return _pickupSendsWithoutGain.GetValueOrDefault(groundObjectId);
    }

    public bool IsIgnored(int groundObjectId, TimeProvider time) => IsIgnored(groundObjectId, time.GetUtcNow());

    public bool IsIgnored(int groundObjectId, DateTimeOffset now)
    {
        lock (_gate)
            return IsIgnoredLocked(groundObjectId, now);
    }

    bool IsIgnoredLocked(int groundObjectId, DateTimeOffset now)
    {
        if (!_ignoreUntil.TryGetValue(groundObjectId, out DateTimeOffset until))
            return false;
        if (now >= until)
        {
            _ignoreUntil.Remove(groundObjectId);
            return false;
        }

        return true;
    }

    public bool IsPositionIgnored(int x, int y, int z, TimeProvider time) =>
        IsPositionIgnored(x, y, z, time.GetUtcNow());

    public bool IsPositionIgnored(int x, int y, int z, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_ignorePositionUntil.TryGetValue(PackPosition(x, y, z), out DateTimeOffset until))
                return false;
            if (now >= until)
            {
                _ignorePositionUntil.Remove(PackPosition(x, y, z));
                return false;
            }

            return true;
        }
    }

    public void Prune(TimeProvider time)
    {
        DateTimeOffset now = time.GetUtcNow();
        lock (_gate)
        {
            foreach (int key in _ignoreUntil.Keys.ToList())
            {
                if (_ignoreUntil[key] <= now)
                    _ignoreUntil.Remove(key);
            }

            foreach (long key in _ignorePositionUntil.Keys.ToList())
            {
                if (_ignorePositionUntil[key] <= now)
                    _ignorePositionUntil.Remove(key);
            }
        }
    }

    internal static long PackPosition(int x, int y, int z)
    {
        int bx = x / PositionBucketUnits;
        int by = y / PositionBucketUnits;
        int bz = z / PositionBucketUnits;
        return ((long)bx << 42) | ((long)(by & 0xFFFFF) << 22) | (uint)(bz & 0xFFFFF);
    }
}
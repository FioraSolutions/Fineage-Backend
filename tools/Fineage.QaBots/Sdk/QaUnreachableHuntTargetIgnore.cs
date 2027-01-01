namespace Fineage.QaBots.Sdk;

/// <summary>Session cooldown for visible NPC object ids the bot cannot reach or damage in melee.</summary>
public sealed class QaUnreachableHuntTargetIgnore
{
    public static readonly TimeSpan DefaultIgnoreTtl = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan StubbornIgnoreTtl = TimeSpan.FromMinutes(3);
    public const int MaxFailedEngagementsBeforeIgnore = 2;

    readonly Dictionary<int, DateTimeOffset> _ignoreUntil = new();
    readonly Dictionary<int, int> _failedEngagements = new();
    readonly object _gate = new();

    public void Ignore(int objectId, TimeSpan ttl, TimeProvider time) =>
        Ignore(objectId, ttl, time.GetUtcNow());

    public void Ignore(int objectId, TimeSpan ttl, DateTimeOffset now)
    {
        if (objectId <= 0)
            return;
        lock (_gate)
            _ignoreUntil[objectId] = now + ttl;
    }

    public void RecordFailedEngagement(int objectId, TimeProvider time, TimeSpan? ttl = null) =>
        RecordFailedEngagement(objectId, time.GetUtcNow(), ttl);

    public void RecordFailedEngagement(int objectId, DateTimeOffset now, TimeSpan? ttl = null)
    {
        if (objectId <= 0)
            return;
        lock (_gate)
        {
            int fails = _failedEngagements.GetValueOrDefault(objectId) + 1;
            _failedEngagements[objectId] = fails;
            if (fails >= MaxFailedEngagementsBeforeIgnore)
                _ignoreUntil[objectId] = now + (ttl ?? StubbornIgnoreTtl);
        }
    }

    public void Clear(int objectId)
    {
        lock (_gate)
        {
            _ignoreUntil.Remove(objectId);
            _failedEngagements.Remove(objectId);
        }
    }

    public void RecordHit(int objectId)
    {
        if (objectId <= 0)
            return;
        lock (_gate)
            _failedEngagements.Remove(objectId);
    }

    public bool IsIgnored(int objectId, TimeProvider time) => IsIgnored(objectId, time.GetUtcNow());

    public bool IsIgnored(int objectId, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_ignoreUntil.TryGetValue(objectId, out DateTimeOffset until))
                return false;
            if (now >= until)
            {
                _ignoreUntil.Remove(objectId);
                _failedEngagements.Remove(objectId);
                return false;
            }

            return true;
        }
    }

    public IReadOnlySet<int> SnapshotIgnoredObjectIds(TimeProvider time)
    {
        DateTimeOffset now = time.GetUtcNow();
        lock (_gate)
        {
            var set = new HashSet<int>();
            foreach (var (id, until) in _ignoreUntil)
            {
                if (until > now)
                    set.Add(id);
            }

            return set;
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
                {
                    _ignoreUntil.Remove(key);
                    _failedEngagements.Remove(key);
                }
            }
        }
    }
}
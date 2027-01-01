namespace Fineage.QaBots.Sdk;

/// <summary>Cross-call cooldown for ground loot the bot cannot pick up (reject, not owner, cap attempts).</summary>
public sealed class QaGroundLootIgnore
{
    public static readonly TimeSpan DefaultIgnoreTtl = TimeSpan.FromSeconds(120);

    readonly Dictionary<int, DateTimeOffset> _ignoreUntil = new();
    readonly object _gate = new();

    public void Ignore(int groundObjectId, TimeSpan ttl, TimeProvider time)
    {
        if (groundObjectId <= 0)
            return;
        lock (_gate)
            _ignoreUntil[groundObjectId] = time.GetUtcNow() + ttl;
    }

    public void Clear(int groundObjectId)
    {
        lock (_gate)
            _ignoreUntil.Remove(groundObjectId);
    }

    public bool IsIgnored(int groundObjectId, TimeProvider time)
    {
        lock (_gate)
        {
            if (!_ignoreUntil.TryGetValue(groundObjectId, out DateTimeOffset until))
                return false;
            if (time.GetUtcNow() >= until)
            {
                _ignoreUntil.Remove(groundObjectId);
                return false;
            }

            return true;
        }
    }

    public void Prune(TimeProvider time)
    {
        lock (_gate)
        {
            DateTimeOffset now = time.GetUtcNow();
            foreach (int key in _ignoreUntil.Keys.ToList())
            {
                if (_ignoreUntil[key] <= now)
                    _ignoreUntil.Remove(key);
            }
        }
    }
}
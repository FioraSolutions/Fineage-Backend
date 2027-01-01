namespace Fineage.QaBots.Sdk;

/// <summary>Session cooldown for hunt/move XY destinations that repeatedly fail (timeouts, exhausted legs).</summary>
public sealed class QaFailedMoveCoordinateIgnore
{
    public static readonly TimeSpan DefaultIgnoreTtl = TimeSpan.FromMinutes(3);

    readonly Dictionary<(int X, int Y), DateTimeOffset> _ignoreUntil = new();
    readonly object _gate = new();

    public void Ignore(int x, int y, TimeProvider time, TimeSpan? ttl = null) =>
        Ignore(x, y, time.GetUtcNow(), ttl);

    public void Ignore(int x, int y, DateTimeOffset now, TimeSpan? ttl = null)
    {
        lock (_gate)
            _ignoreUntil[(x, y)] = now + (ttl ?? DefaultIgnoreTtl);
    }

    public bool IsIgnored(int x, int y, TimeProvider time) => IsIgnored(x, y, time.GetUtcNow());

    public bool IsIgnored(int x, int y, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_ignoreUntil.TryGetValue((x, y), out DateTimeOffset until))
                return false;
            if (now >= until)
            {
                _ignoreUntil.Remove((x, y));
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
            foreach ((int x, int y) in _ignoreUntil.Keys.ToList())
            {
                if (_ignoreUntil[(x, y)] <= now)
                    _ignoreUntil.Remove((x, y));
            }
        }
    }
}
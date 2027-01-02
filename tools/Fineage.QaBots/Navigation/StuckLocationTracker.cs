namespace Fineage.QaBots.Navigation;

/// <summary>Records structured stuck samples into a shared <see cref="NavigationHotspotStore"/>.</summary>
public sealed class StuckLocationTracker
{
    readonly NavigationHotspotStore _store;
    readonly string _botName;
    readonly object _gate = new();
    long? _pendingRecoverySampleId;
    (int X, int Y)? _lastStuckCell;
    int _repeatStuckAtCell;
    DateTimeOffset _repeatWindowStart;
    bool _oscillationRecordedInWindow;

    public StuckLocationTracker(NavigationHotspotStore store, string botName)
    {
        _store = store;
        _botName = string.IsNullOrWhiteSpace(botName) ? "unknown" : botName.Trim();
    }

    public string BotName => _botName;

    public NavigationHotspotStore Store => _store;

    public void RecordStuck(int x, int y, int z, string reason, bool recovered = false, DateTimeOffset? at = null)
    {
        string normalizedReason = NormalizeReason(reason);
        DateTimeOffset timestamp = at ?? DateTimeOffset.UtcNow;
        (int rx, int ry) = L2MapTile.MapRegionOf(x, y);
        var sample = new StuckLocationSample(
            Id: 0,
            x,
            y,
            z,
            rx,
            ry,
            _botName,
            normalizedReason,
            timestamp,
            recovered);

        lock (_gate)
        {
            long id = _store.Record(sample);
            if (!recovered)
                _pendingRecoverySampleId = id;
            TrackOscillation(x, y, z, normalizedReason, timestamp);
        }
    }

    public void NotifyRecovered()
    {
        lock (_gate)
        {
            if (_pendingRecoverySampleId is long id)
            {
                _store.MarkRecovered(id);
                _pendingRecoverySampleId = null;
            }
        }
    }

    void TrackOscillation(int x, int y, int z, string reason, DateTimeOffset at)
    {
        if (string.Equals(reason, "oscillation", StringComparison.Ordinal))
            return;

        (int bx, int by) = L2MapTile.SpatialBucket(x, y, NavigationHotspotStore.DefaultBucketSize);
        if (_lastStuckCell is { } last && last.X == bx && last.Y == by)
        {
            if (at - _repeatWindowStart > TimeSpan.FromMinutes(2))
            {
                _repeatStuckAtCell = 1;
                _repeatWindowStart = at;
                _oscillationRecordedInWindow = false;
            }
            else
            {
                _repeatStuckAtCell++;
                if (_repeatStuckAtCell >= 3 && !_oscillationRecordedInWindow)
                {
                    _oscillationRecordedInWindow = true;
                    (int rx, int ry) = L2MapTile.MapRegionOf(x, y);
                    _store.Record(new StuckLocationSample(
                        0, x, y, z, rx, ry, _botName, "oscillation", at, false));
                }
            }
        }
        else
        {
            _lastStuckCell = (bx, by);
            _repeatStuckAtCell = 1;
            _repeatWindowStart = at;
            _oscillationRecordedInWindow = false;
        }
    }

    static string NormalizeReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return "unknown";
        ReadOnlySpan<char> span = reason.AsSpan().Trim();
        if (span.StartsWith("leg_failed", StringComparison.OrdinalIgnoreCase))
            return "stuck_recovery";
        if (span.StartsWith("no_polyline_progress", StringComparison.OrdinalIgnoreCase))
            return "stuck_recovery";
        if (span.Contains("no geo route", StringComparison.OrdinalIgnoreCase)
            || span.Contains("world route not found", StringComparison.OrdinalIgnoreCase))
            return "unreachable_route";
        if (span.StartsWith("stall", StringComparison.OrdinalIgnoreCase)
            || span.Contains("/unstuck", StringComparison.Ordinal))
            return "stuck_recovery";
        if (span.Contains("gatekeeper", StringComparison.OrdinalIgnoreCase))
            return "unreachable_route";
        if (span.Equals("oscillation".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return "oscillation";
        return reason.Length > 96 ? reason[..96] : reason;
    }
}
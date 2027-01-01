using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Supervisor.LifeReview;

/// <summary>
/// Accumulates per-window life metrics across relogs and death XP loss (segment baselines reset on relog/counter drop).
/// </summary>
public sealed class QaLifeReviewTracker
{
    readonly TimeSpan _interval;
    DateTimeOffset _windowOpenedAt;
    bool _windowOpen;

    int _deathsBaseline;
    long _lastObservedExp;
    int _lastObservedLevel;
    long _lastObservedAdena;
    int _lastTrackerDeaths;

    int _levelAtWindowStart;
    int _accumulatedDeaths;
    int _accumulatedLevelUps;
    long _accumulatedNetExp;
    long _accumulatedAdenaDelta;
    int _relogsInWindow;
    TimeSpan _huntActiveSeconds;
    TimeSpan _idleStuckSeconds;
    DateTimeOffset? _lastHuntProgressAt;
    DateTimeOffset? _lastSampleAt;
    bool _huntExpectedInWindow;
    readonly HashSet<string> _zonesVisited = new(StringComparer.OrdinalIgnoreCase);
    string _currentLocation = "outside";
    int _consumableBurn;
    int _ledgerChangesBaseline;
    string? _catalogError;
    bool _catalogReferenced;

    public QaLifeReviewTracker(TimeSpan interval) => _interval = interval;

    public TimeSpan Interval => _interval;

    public bool HasOpenWindow => _windowOpen;

    public bool IsWindowDue(DateTimeOffset now) =>
        _windowOpen && now - _windowOpenedAt >= _interval;

    public void EnsureWindowOpen(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        if (_windowOpen)
            return;
        OpenWindow(ctx, snapshot, now);
    }

    public void NoteRelog(QaBehaviorContext ctx, QaWorldSnapshot snapshot, TimeProvider time)
    {
        EnsureWindowOpen(ctx, snapshot, time.GetUtcNow());
        _relogsInWindow++;
        ResyncObservationBaselines(ctx, snapshot);
        _lastSampleAt = time.GetUtcNow();
    }

    public void ObserveStep(
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        IQaBehavior behavior,
        TimeProvider time)
    {
        DateTimeOffset now = time.GetUtcNow();
        EnsureWindowOpen(ctx, snapshot, now);

        int trackerDeaths = ctx.Bot.ObservationLog.Tracker.SelfDeaths;
        if (trackerDeaths < _deathsBaseline)
            ResyncObservationBaselines(ctx, snapshot);
        else if (trackerDeaths > _lastTrackerDeaths)
        {
            _accumulatedDeaths += trackerDeaths - _lastTrackerDeaths;
            _lastTrackerDeaths = trackerDeaths;
        }

        _currentLocation = ResolveLocationLabel(ctx, behavior, this);
        _zonesVisited.Add(_currentLocation);
        if (IsHuntBehavior(behavior.Name))
            _huntExpectedInWindow = true;

        TrackTimeAndStuck(snapshot, behavior, now);

        ApplySnapshotTotals(snapshot);
        TrackConsumables(ctx);
        _lastSampleAt = now;
    }

    void ApplySnapshotTotals(QaWorldSnapshot snapshot)
    {
        if (snapshot.Level > _lastObservedLevel)
            _accumulatedLevelUps += snapshot.Level - _lastObservedLevel;

        _accumulatedNetExp += snapshot.Exp - _lastObservedExp;
        _lastObservedExp = snapshot.Exp;
        _lastObservedLevel = snapshot.Level;

        _accumulatedAdenaDelta += snapshot.Inventory.Adena - _lastObservedAdena;
        _lastObservedAdena = snapshot.Inventory.Adena;
    }

    public QaLifeReviewDigest CloseWindow(QaWorldSnapshot snapshot, DateTimeOffset now, bool forceIncomplete)
    {
        if (!_windowOpen)
            throw new InvalidOperationException("life review window was never opened");

        ApplySnapshotTotals(snapshot);

        TimeSpan duration = now - _windowOpenedAt;
        bool incomplete = forceIncomplete || duration + TimeSpan.FromSeconds(1) < _interval;
        double hours = Math.Max(duration.TotalHours, 1.0 / 3600.0);

        var digest = new QaLifeReviewDigest(
            _windowOpenedAt,
            now,
            incomplete,
            _levelAtWindowStart,
            snapshot.Level,
            _accumulatedLevelUps,
            _accumulatedNetExp,
            _accumulatedNetExp / hours,
            _accumulatedAdenaDelta,
            _accumulatedDeaths,
            _relogsInWindow,
            _zonesVisited.OrderBy(z => z, StringComparer.Ordinal).ToList(),
            _currentLocation,
            _idleStuckSeconds,
            _consumableBurn,
            _huntExpectedInWindow,
            _huntActiveSeconds,
            _catalogReferenced,
            _catalogError);

        _windowOpen = false;
        return digest;
    }

    void OpenWindow(QaBehaviorContext ctx, QaWorldSnapshot snapshot, DateTimeOffset now)
    {
        _windowOpenedAt = now;
        _windowOpen = true;
        _levelAtWindowStart = snapshot.Level;
        _accumulatedDeaths = 0;
        _accumulatedLevelUps = 0;
        _accumulatedNetExp = 0;
        _accumulatedAdenaDelta = 0;
        _relogsInWindow = 0;
        _huntActiveSeconds = TimeSpan.Zero;
        _idleStuckSeconds = TimeSpan.Zero;
        _huntExpectedInWindow = false;
        _zonesVisited.Clear();
        _consumableBurn = 0;
        _catalogError = null;
        _catalogReferenced = false;
        _ledgerChangesBaseline = ctx.Ledger.Changes.Count;
        ResyncObservationBaselines(ctx, snapshot);
        _lastSampleAt = now;
    }

    void ResyncObservationBaselines(QaBehaviorContext ctx, QaWorldSnapshot snapshot)
    {
        int deaths = ctx.Bot.ObservationLog.Tracker.SelfDeaths;
        _deathsBaseline = deaths;
        _lastTrackerDeaths = deaths;
        _lastObservedExp = snapshot.Exp;
        _lastObservedLevel = snapshot.Level;
        _lastObservedAdena = snapshot.Inventory.Adena;
        _lastHuntProgressAt = null;
    }

    void TrackTimeAndStuck(QaWorldSnapshot snapshot, IQaBehavior behavior, DateTimeOffset now)
    {
        if (_lastSampleAt is not { } prev)
            return;

        TimeSpan dt = now - prev;
        if (dt <= TimeSpan.Zero)
            return;

        if (IsHuntBehavior(behavior.Name))
        {
            _huntActiveSeconds += dt;
            long expBefore = _lastObservedExp;
            if (snapshot.Exp > expBefore || snapshot.Level > _lastObservedLevel)
                _lastHuntProgressAt = now;
            else if (_lastHuntProgressAt is not null && now - _lastHuntProgressAt.Value >= TimeSpan.FromSeconds(30))
                _idleStuckSeconds += dt;
        }
        else if (behavior.ActivityExpectation == QaBehaviorActivityExpectation.ExpectsActivity)
            _idleStuckSeconds += dt;
    }

    void TrackConsumables(QaBehaviorContext ctx)
    {
        foreach (var change in ctx.Ledger.Changes.Skip(_ledgerChangesBaseline))
        {
            if (change.Cause == QaInventoryChangeCause.Shop &&
                change.Detail.Contains("soulshot", StringComparison.OrdinalIgnoreCase))
                _consumableBurn++;
            if (change.Cause == QaInventoryChangeCause.UseItem &&
                (change.Detail.Contains("shot", StringComparison.OrdinalIgnoreCase) ||
                 change.Detail.Contains("consumable", StringComparison.OrdinalIgnoreCase)))
                _consumableBurn++;
        }
    }

    public void NoteCatalogError(string message)
    {
        _catalogReferenced = true;
        _catalogError = message;
        _zonesVisited.Add("catalog_error");
    }

    static bool IsHuntBehavior(string name) =>
        name is "grind_hunting_ground" or "fight" or "assert_acis_kill_reward" or "skill_rotation" or "grind_level";

    public static string ResolveLocationLabel(QaBehaviorContext ctx, IQaBehavior behavior, QaLifeReviewTracker tracker)
    {
        if (!IsHuntBehavior(behavior.Name))
            return "outside";

        var step = ctx.CurrentStep;
        string? groundId = step?.HuntingGroundId ?? ctx.Scenario.HuntingGroundId;
        if (!string.IsNullOrWhiteSpace(groundId))
        {
            try
            {
                return HuntingGroundSelector.Require(groundId).Id;
            }
            catch (InvalidOperationException ex)
            {
                tracker.NoteCatalogError(ex.Message);
                return "catalog_error";
            }
        }

        try
        {
            int level = ctx.Bot.ObservationLog.Tracker.SelfLevel;
            if (level <= 0)
                level = 1;
            return HuntingGroundSelector.SelectForLevel(level, groundId).Id;
        }
        catch (InvalidOperationException ex)
        {
            tracker.NoteCatalogError(ex.Message);
            return "catalog_error";
        }
    }
}
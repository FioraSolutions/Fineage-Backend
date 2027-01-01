using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

public enum QaActivityTrackerMode
{
    /// <summary><see cref="ProgressInvariant"/> — progress counter only.</summary>
    SmokeProgressOnly,

    /// <summary><see cref="SoakProgressInvariant"/> — progress, level, or move since last checkpoint.</summary>
    SoakActivity,
}

/// <summary>
/// Shared progress/stall state for smoke and soak invariants plus supervisor displacement stalls (one instance per bot context).
/// </summary>
public sealed class QaSharedActivityTracker
{
    sealed record Checkpoint(long Progress, int X, int Y, int Level, DateTimeOffset At);

    Checkpoint? _invariantLast;
    int _windowStartX;
    int _windowStartY;
    bool _windowOpen;
    DateTimeOffset _windowStartAt;

    public IEnumerable<QaInvariantFinding> CheckInvariant(
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        TimeSpan stallBudget,
        QaActivityTrackerMode mode,
        TimeProvider time)
    {
        DateTimeOffset now = time.GetUtcNow();
        if (_invariantLast is not { } prev)
        {
            _invariantLast = new Checkpoint(ctx.ProgressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
            yield break;
        }

        bool progressed = mode switch
        {
            QaActivityTrackerMode.SmokeProgressOnly => ctx.ProgressCounter > prev.Progress,
            QaActivityTrackerMode.SoakActivity => ctx.ProgressCounter > prev.Progress ||
                                                  snapshot.Level > prev.Level ||
                                                  Distance(snapshot.X, snapshot.Y, prev.X, prev.Y) >= 40,
            _ => ctx.ProgressCounter > prev.Progress
        };

        if (progressed)
        {
            _invariantLast = new Checkpoint(ctx.ProgressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
            yield break;
        }

        if (now - prev.At < stallBudget)
            yield break;

        string code = mode == QaActivityTrackerMode.SoakActivity ? "soak_progress_stall" : "progress_stall";
        string detail = mode == QaActivityTrackerMode.SoakActivity
            ? $"no soak activity for {stallBudget.TotalSeconds:0}s (progress/level/move unchanged)"
            : $"no progress for {stallBudget.TotalSeconds:0}s at step {ctx.CurrentStepId}; {QaStepDiagnostics.Describe(ctx)}";

        yield return new QaInvariantFinding(
            mode == QaActivityTrackerMode.SoakActivity ? "SoakProgressInvariant" : "ProgressInvariant",
            code,
            detail,
            ctx.Bot.BotId,
            ctx.CurrentStepId,
            ctx.CurrentQuestIdForReport,
            Stuck: true,
            now);
        _invariantLast = new Checkpoint(ctx.ProgressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
    }

    public QaSupervisorStallSignal? CheckSupervisorDisplacementStall(
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        IQaBehavior behavior,
        TimeSpan stallBudget,
        TimeProvider time)
    {
        if (behavior.ActivityExpectation == QaBehaviorActivityExpectation.Passive)
            return null;
        if (snapshot.MaxHp > 0 && snapshot.CurHp <= 0)
            return null;

        DateTimeOffset now = time.GetUtcNow();

        if (_invariantLast is not { } prev)
        {
            _invariantLast = new Checkpoint(ctx.ProgressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
            OpenWindow(snapshot, now);
            return null;
        }

        bool milestone = ctx.ProgressCounter > prev.Progress ||
                         snapshot.Level > prev.Level ||
                         Distance(snapshot.X, snapshot.Y, _windowStartX, _windowStartY) >= 40;

        if (milestone)
        {
            _invariantLast = new Checkpoint(ctx.ProgressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
            OpenWindow(snapshot, now);
            return null;
        }

        if (!_windowOpen)
            OpenWindow(snapshot, now);

        if (now - _windowStartAt < stallBudget)
            return null;

        int displacement = Distance(snapshot.X, snapshot.Y, _windowStartX, _windowStartY);
        if (displacement >= 40)
        {
            OpenWindow(snapshot, now);
            _invariantLast = new Checkpoint(ctx.ProgressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
            return null;
        }

        var signal = new QaSupervisorStallSignal(
            ctx.Bot.BotId,
            ctx.CurrentStepId ?? "",
            behavior.Name,
            displacement,
            stallBudget,
            now);
        OpenWindow(snapshot, now);
        _invariantLast = new Checkpoint(ctx.ProgressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
        return signal;
    }

    void OpenWindow(QaWorldSnapshot snapshot, DateTimeOffset at)
    {
        _windowStartX = snapshot.X;
        _windowStartY = snapshot.Y;
        _windowStartAt = at;
        _windowOpen = true;
    }

    static int Distance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }
}

public sealed record QaSupervisorStallSignal(
    int BotId,
    string StepId,
    string Behavior,
    int DisplacementFromWindowStart,
    TimeSpan StallBudget,
    DateTimeOffset At);
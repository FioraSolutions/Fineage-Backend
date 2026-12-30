using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Invariants;

/// <summary>Detects per-bot soak stalls from progress counter and world movement.</summary>
public sealed class SoakActivityTracker
{
    readonly Dictionary<int, (long Progress, int X, int Y, int Level, DateTimeOffset At)> _last = new();

    public IEnumerable<SoakActivityFinding> Record(
        int botId,
        long progressCounter,
        QaWorldSnapshot snapshot,
        TimeSpan stallBudget,
        DateTimeOffset now,
        string stepId)
    {
        if (!_last.TryGetValue(botId, out var prev))
        {
            _last[botId] = (progressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
            yield break;
        }

        bool progressed = progressCounter > prev.Progress ||
                          snapshot.Level > prev.Level ||
                          Distance(snapshot.X, snapshot.Y, prev.X, prev.Y) >= 40;

        if (progressed)
        {
            _last[botId] = (progressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
            yield break;
        }

        if (now - prev.At < stallBudget)
            yield break;

        yield return new SoakActivityFinding(
            botId,
            stepId,
            $"no soak activity for {stallBudget.TotalSeconds:0}s (progress/level/move unchanged)");
        _last[botId] = (progressCounter, snapshot.X, snapshot.Y, snapshot.Level, now);
    }

    static int Distance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }
}

public sealed record SoakActivityFinding(int BotId, string StepId, string Detail);
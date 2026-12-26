namespace Fineage.Security.Behavior;

public static class BehavioralFeatureExtractor
{
    public const int FeatureVersion = 1;

    public static BehavioralFeatureSnapshot ExtractFromEvents(
        IReadOnlyList<BehavioralGameplayEvent> events,
        long nowUnixMs,
        long sessionEnteredMs)
    {
        var buffer = new BehavioralEventRingBuffer(Math.Max(events.Count, 16));
        foreach (BehavioralGameplayEvent ev in events)
            buffer.Add(ev);
        return Extract(buffer, nowUnixMs, sessionEnteredMs);
    }

    internal static BehavioralFeatureSnapshot Extract(
        BehavioralEventRingBuffer events,
        long nowUnixMs,
        long sessionEnteredMs)
    {
        long windowStart = nowUnixMs - BehavioralEventSchema.FeatureWindowMilliseconds;
        var window = new List<BehavioralGameplayEvent>(BehavioralEventSchema.MaxEventsPerCharacter);
        events.CopyWindowTo(windowStart, window);
        long sessionDuration = sessionEnteredMs > 0 ? Math.Max(0, nowUnixMs - sessionEnteredMs) : 0;
        if (window.Count == 0)
            return BehavioralFeatureSnapshot.Empty(sessionDuration);

        var actionTimes = new List<long>(window.Count);
        var pathCells = new List<long>(window.Count);
        foreach (BehavioralGameplayEvent ev in window)
        {
            if (ev.Kind is BehavioralGameplayEventKind.MoveStart or BehavioralGameplayEventKind.AttackIntent)
            {
                actionTimes.Add(ev.UnixMilliseconds);
                pathCells.Add(QuantizeCell(ev.X, ev.Y));
            }
        }

        if (actionTimes.Count == 0)
            return BehavioralFeatureSnapshot.Empty(sessionDuration);

        actionTimes.Sort();
        var intervals = new List<double>(actionTimes.Count - 1);
        for (int i = 1; i < actionTimes.Count; i++)
            intervals.Add(actionTimes[i] - actionTimes[i - 1]);

        double mean = intervals.Count > 0 ? intervals.Average() : 0;
        double stdDev = StdDev(intervals, mean);
        double cv = mean > 1e-3 ? stdDev / mean : double.PositiveInfinity;

        int distinctCells = pathCells.Distinct().Count();
        int loopRepeats = CountRouteLoopRepeats(pathCells);
        string context = ClassifyContext(actionTimes.Count, distinctCells, sessionDuration);

        return new BehavioralFeatureSnapshot(
            actionTimes.Count,
            mean,
            stdDev,
            cv,
            distinctCells,
            loopRepeats,
            sessionDuration,
            context);
    }

    public static long QuantizeCell(int x, int y)
    {
        int qx = x >> BehavioralEventSchema.PathCellQuantizeShift;
        int qy = y >> BehavioralEventSchema.PathCellQuantizeShift;
        return ((long)qx << 32) | (uint)qy;
    }

    static double StdDev(IReadOnlyList<double> values, double mean)
    {
        if (values.Count == 0)
            return 0;
        double sumSq = 0;
        foreach (double v in values)
        {
            double d = v - mean;
            sumSq += d * d;
        }

        return Math.Sqrt(sumSq / values.Count);
    }

    static int CountRouteLoopRepeats(IReadOnlyList<long> cells)
    {
        const int loopLen = 4;
        if (cells.Count < loopLen * 2)
            return 0;

        int repeats = 0;
        for (int start = 0; start <= cells.Count - loopLen * 2; start++)
        {
            bool match = true;
            for (int j = 0; j < loopLen; j++)
            {
                if (cells[start + j] != cells[start + loopLen + j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
                repeats++;
        }

        if (repeats > 0)
            return repeats;

        // Cyclic route: count how often the first loopLen cells reappear as a block later in the walk.
        for (int start = loopLen; start <= cells.Count - loopLen; start++)
        {
            bool match = true;
            for (int j = 0; j < loopLen; j++)
            {
                if (cells[j] != cells[start + j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
                repeats++;
        }

        return repeats;
    }

    static string ClassifyContext(int actionCount, int distinctCells, long sessionDurationMs)
    {
        if (sessionDurationMs >= 3 * 60 * 60_000 && actionCount >= 30)
            return "long_session_grind";
        if (actionCount >= 40 && distinctCells <= 12 && sessionDurationMs >= 20 * 60_000)
            return "farming_dense";
        if (actionCount < 10)
            return "sparse";
        return "general_gameplay";
    }
}
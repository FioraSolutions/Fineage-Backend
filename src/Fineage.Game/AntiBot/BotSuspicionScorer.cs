namespace Fineage.Game.AntiBot;

/// <summary>Deterministic 0–100 suspicion scoring from per-character telemetry.</summary>
public static class BotSuspicionScorer
{
    public const int ScoreVersion = 1;
    public const int MinimumActionSamples = 12;
    public const int PathCellQuantizeShift = 8;
    public const int InstantReactionThresholdMilliseconds = 150;
    public const int InstantReactionMinHits = 3;
    public const int MultiboxMinAccounts = 2;

    public static readonly BotSuspicionReasonTag RoboticCadenceTag = new(
        "robotic_cadence",
        "Robotic action timing (very low variance between combat actions)",
        35);

    public static readonly BotSuspicionReasonTag MarathonSessionTag = new(
        "marathon_session",
        "Marathon session (16+ hours active without a meaningful break)",
        25);

    public static readonly BotSuspicionReasonTag InstantRespawnTag = new(
        "instant_respawn",
        "Instant mob targeting (repeated attacks within 150ms of spawn)",
        30);

    public static readonly BotSuspicionReasonTag MultiboxSyncTag = new(
        "multibox_sync",
        "Synchronized actions from multiple accounts on the same network",
        30);

    public static readonly BotSuspicionReasonTag PathLoopTag = new(
        "path_loop",
        "Repetitive movement loop (low path diversity)",
        40);

    public static BotSuspicionScore Score(in BotSuspicionCharacterTelemetry state, long nowUnixMs)
    {
        var reasons = new List<BotSuspicionReasonTag>(4);

        if (state.ContinuousActiveMilliseconds(nowUnixMs) >= BotSuspicionCharacterTelemetry.MarathonActiveMilliseconds)
            reasons.Add(MarathonSessionTag);

        if (state.InstantSpawnReactionHits >= InstantReactionMinHits)
            reasons.Add(InstantRespawnTag);

        if (state.MultiboxSyncHits >= 2)
            reasons.Add(MultiboxSyncTag);

        var actionTimes = new List<long>(BotSuspicionCharacterTelemetry.ActionTimestampCapacity);
        state.CopyActionTimes(actionTimes);
        if (actionTimes.Count < MinimumActionSamples)
            return reasons.Count == 0 ? BotSuspicionScore.None : new BotSuspicionScore(Math.Min(100, reasons.Sum(r => r.Points)), reasons);

        actionTimes.Sort();
        var intervals = new List<double>(actionTimes.Count - 1);
        for (int i = 1; i < actionTimes.Count; i++)
            intervals.Add(actionTimes[i] - actionTimes[i - 1]);

        if (intervals.Count > 0)
        {
            double mean = intervals.Average();
            double stdDev = StdDev(intervals, mean);
            double cv = mean > 1e-3 ? stdDev / mean : double.PositiveInfinity;
            if (cv < 0.08 && mean is >= 400 and <= 5_000)
                reasons.Add(RoboticCadenceTag);
        }

        var cells = new List<long>(BotSuspicionCharacterTelemetry.PathCellCapacity);
        state.CopyPathCells(cells);
        if (cells.Count >= 8)
        {
            int distinct = cells.Distinct().Count();
            int loopRepeats = CountRouteLoopRepeats(cells);
            if (loopRepeats >= 4 && distinct <= 10)
                reasons.Add(PathLoopTag);
        }

        int total = Math.Min(100, reasons.Sum(r => r.Points));
        return new BotSuspicionScore(total, reasons);
    }

    public static IReadOnlyList<BotSuspicionSnapshot> GetFlaggedSnapshots(
        IReadOnlyDictionary<int, BotSuspicionCharacterTelemetry> characters,
        int minScore,
        int limit,
        long nowUnixMs)
    {
        if (characters.Count == 0 || limit <= 0)
            return Array.Empty<BotSuspicionSnapshot>();

        var flagged = new List<BotSuspicionSnapshot>(Math.Min(characters.Count, limit));
        foreach (BotSuspicionCharacterTelemetry state in characters.Values)
        {
            BotSuspicionScore score = Score(state, nowUnixMs);
            if (score.Total < minScore)
                continue;
            flagged.Add(new BotSuspicionSnapshot(
                state.CharacterObjectId,
                state.Account,
                score.Total,
                score.Reasons,
                nowUnixMs));
        }

        flagged.Sort((a, b) => b.Score.CompareTo(a.Score));
        if (flagged.Count > limit)
            flagged.RemoveRange(limit, flagged.Count - limit);
        return flagged;
    }

    public static long QuantizeCell(int x, int y)
    {
        int qx = x >> PathCellQuantizeShift;
        int qy = y >> PathCellQuantizeShift;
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

        return repeats;
    }
}
namespace Fineage.QaBots.Brain;

/// <summary>Human-like delays — must use a timing-only RNG, never the policy decision RNG.</summary>
public static class QaHumanTiming
{
    public const int TimingSeedMultiplier = 42019;
    public const int TimingSeedOffset = 101;

    public static Random CreateTimingRng(int scenarioSeed, int botId) =>
        new(scenarioSeed * TimingSeedMultiplier + botId * 97 + TimingSeedOffset);

    public static TimeSpan BetweenDecisions(Random timingRng) =>
        TimeSpan.FromMilliseconds(120 + timingRng.Next(380));

    public static TimeSpan AfterCombat(Random timingRng) =>
        TimeSpan.FromMilliseconds(200 + timingRng.Next(600));

    public static TimeSpan AfterShop(Random timingRng) =>
        TimeSpan.FromMilliseconds(400 + timingRng.Next(900));

    public static TimeSpan AfterDeathRecovery(Random timingRng) =>
        TimeSpan.FromMilliseconds(500 + timingRng.Next(1200));

    public static async Task DelayAsync(Random timingRng, Func<Random, TimeSpan> picker, CancellationToken ct)
    {
        TimeSpan delay = picker(timingRng);
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay, ct);
    }
}
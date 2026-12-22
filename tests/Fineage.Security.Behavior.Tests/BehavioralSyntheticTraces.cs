using Fineage.Security.Behavior;

namespace Fineage.Security.Behavior.Tests;

/// <summary>Labeled server-side event traces for calibration tests (#1194).</summary>
static class BehavioralSyntheticTraces
{
    public static IReadOnlyList<BehavioralGameplayEvent> CasualPlayer(long startMs)
    {
        var random = new Random(42);
        var events = new List<BehavioralGameplayEvent>(40);
        events.Add(SessionEnter(startMs, 1001));
        long t = startMs;
        for (int i = 0; i < 22; i++)
        {
            t += random.Next(900, 2400);
            int x = 80_000 + random.Next(-3, 4) * 400;
            int y = 140_000 + random.Next(-3, 4) * 400;
            events.Add(Move(t, 1001, x, y));
            t += random.Next(400, 1200);
            events.Add(Attack(t, 1001, 50_000 + random.Next(100, 300)));
        }

        return events;
    }

    public static IReadOnlyList<BehavioralGameplayEvent> MacroLikeBot(long startMs)
    {
        var events = new List<BehavioralGameplayEvent>(40);
        events.Add(SessionEnter(startMs, 2002));
        long t = startMs;
        for (int i = 0; i < 24; i++)
        {
            t += 1200;
            events.Add(i % 2 == 0 ? Move(t, 2002, 82_000, 143_000) : Attack(t, 2002, 50001));
        }

        return events;
    }

    public static IReadOnlyList<BehavioralGameplayEvent> RouteLoopBot(long startMs)
    {
        var cells = new (int x, int y)[]
        {
            (81_000, 142_000),
            (81_500, 142_500),
            (82_000, 143_000),
            (81_500, 143_500),
        };
        var events = new List<BehavioralGameplayEvent>(80);
        events.Add(SessionEnter(startMs, 3003));
        long t = startMs;
        for (int loop = 0; loop < 8; loop++)
        {
            foreach ((int x, int y) in cells)
            {
                t += 1000;
                events.Add(Move(t, 3003, x, y));
                t += 1000;
                events.Add(Attack(t, 3003, 60_001));
            }
        }

        return events;
    }

    public static IReadOnlyList<BehavioralGameplayEvent> HardcoreGrinder(long nowMs)
    {
        var random = new Random(7);
        var events = new List<BehavioralGameplayEvent>(90);
        const long fourHoursMs = 4 * 60 * 60_000;
        long sessionStart = nowMs - fourHoursMs;
        if (sessionStart < 0)
            throw new ArgumentOutOfRangeException(nameof(nowMs), "nowMs must be at least four hours from epoch for this trace.");
        events.Add(SessionEnter(sessionStart, 4004));
        long t = nowMs - (4 * 60_000);
        for (int i = 0; i < 40; i++)
        {
            t += random.Next(1100, 2800);
            events.Add(Move(t, 4004, 83_000 + random.Next(-2, 3) * 300, 144_000 + random.Next(-2, 3) * 300));
            t += random.Next(600, 1500);
            events.Add(Attack(t, 4004, 70_001));
        }

        return events;
    }

    static BehavioralGameplayEvent SessionEnter(long t, int objectId) =>
        BehavioralGameplayEvent.Create(t, objectId, $"acct{objectId}", BehavioralGameplayEventKind.SessionEnter, 0, 0, 0);

    static BehavioralGameplayEvent Move(long t, int objectId, int x, int y) =>
        BehavioralGameplayEvent.Create(t, objectId, $"acct{objectId}", BehavioralGameplayEventKind.MoveStart, x, y, 0);

    static BehavioralGameplayEvent Attack(long t, int objectId, int targetId) =>
        BehavioralGameplayEvent.Create(t, objectId, $"acct{objectId}", BehavioralGameplayEventKind.AttackIntent, 0, 0, 0, targetId);
}
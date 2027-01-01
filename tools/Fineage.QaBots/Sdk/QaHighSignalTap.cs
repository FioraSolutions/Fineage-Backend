using Fineage.LoadTest.Bot;

namespace Fineage.QaBots.Sdk;

/// <summary>Feeds rejects, deaths, and XP deltas into the high-signal ring without recording every move packet.</summary>
public sealed class QaHighSignalTap
{
    int _rejectIndex;
    int _selfDeaths;
    long _lastExp;
    int _lastLevel;

    public void Refresh(FineageBotClient bot, QaHighSignalRingBuffer ring, TimeProvider time)
    {
        var tracker = bot.ObservationLog.Tracker;
        var rejects = tracker.RejectLog;
        while (_rejectIndex < rejects.Count)
        {
            var (at, code) = rejects[_rejectIndex++];
            ring.Record("reject", code, "inbound Reject", at == default ? time.GetUtcNow() : at);
        }

        int deaths = tracker.SelfDeaths;
        if (deaths > _selfDeaths)
        {
            int delta = deaths - _selfDeaths;
            _selfDeaths = deaths;
            ring.Record("death", "player_death", $"self deaths +{delta} (total {deaths})", time.GetUtcNow());
        }

        long exp = tracker.SelfExp;
        int level = tracker.SelfLevel;
        if (exp > _lastExp || level > _lastLevel)
        {
            ring.Record(
                "xp",
                "exp_or_level",
                $"level {level} exp {exp}",
                time.GetUtcNow());
            _lastExp = exp;
            _lastLevel = level;
        }
    }
}
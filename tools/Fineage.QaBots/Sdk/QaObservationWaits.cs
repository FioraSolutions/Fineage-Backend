using Fineage.LoadTest.Bot;

namespace Fineage.QaBots.Sdk;

/// <summary>Poll <see cref="BotObservationLog"/> until vitals or targets are ready (post-packet, not same-tick).</summary>
public static class QaObservationWaits
{
    public static async Task<QaActionResult> WaitForSelfVitalsAsync(
        FineageBotClient bot,
        TimeSpan budget,
        CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (bot.ObservationLog.Tracker.SelfVitalsFromServer)
                return new QaActionResult.Ok("self vitals received from server");
            await Task.Delay(50, ct);
        }

        return new QaActionResult.Timeout("self UserInfo/StatusUpdate vitals not received before budget");
    }

    public static async Task<QaActionResult> WaitForKillExpDeltaAsync(
        FineageBotClient bot,
        long expBefore,
        int spBefore,
        int killsBefore,
        TimeSpan budget,
        CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var t = bot.ObservationLog.Tracker;
            if (t.KillsBySelf != killsBefore + 1)
            {
                if (t.KillsBySelf > killsBefore + 1)
                {
                    return new QaActionResult.Refused(
                        "multiple_kills",
                        $"expected exactly one kill ({killsBefore}->{killsBefore + 1}), observed {t.KillsBySelf}");
                }

                await Task.Delay(50, ct);
                continue;
            }

            if (t.SelfExp != expBefore || t.SelfSp != spBefore)
                return new QaActionResult.Ok("kill counted and vitals delta observed");

            await Task.Delay(50, ct);
        }

        return new QaActionResult.Timeout("kill reward XP/SP packet not observed before budget");
    }

    public static async Task<(QaActionResult Result, int TargetObjectId)> WaitForAttackTargetAsync(
        FineageBotClient bot,
        int? fightTemplate,
        int maxRange,
        TimeSpan budget,
        CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (bot.ObservationLog.TryPickAttackTarget(fightTemplate, maxRange, out int targetObjectId))
                return (new QaActionResult.Ok($"target {targetObjectId} in range"), targetObjectId);
            await Task.Delay(200, ct);
        }

        return (new QaActionResult.Timeout("no attack target in range before budget"), 0);
    }
}
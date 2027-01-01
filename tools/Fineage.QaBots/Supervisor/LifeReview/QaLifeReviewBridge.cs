using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Supervisor.LifeReview;

public static class QaLifeReviewBridge
{
    public static void ObserveAfterStep(
        QaLifeReviewHost? host,
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        IQaBehavior behavior,
        string runId,
        string commit,
        TimeProvider time)
    {
        ctx.LifeReview.ObserveStep(ctx, snapshot, behavior, time);
        if (host is null)
            return;

        DateTimeOffset now = time.GetUtcNow();
        if (!ctx.LifeReview.IsWindowDue(now))
            return;

        EnqueueWindow(host, ctx, snapshot, runId, commit, incomplete: false, time);
    }

    public static async Task FlushAtRunEndAsync(
        QaLifeReviewHost? host,
        IReadOnlyList<QaBehaviorContext> contexts,
        string runId,
        string commit,
        TimeProvider time,
        CancellationToken ct)
    {
        if (host is null)
            return;

        foreach (var ctx in contexts)
        {
            if (!ctx.LifeReview.HasOpenWindow)
                continue;

            QaWorldSnapshot snapshot;
            try
            {
                snapshot = await ctx.Channel.ObserveAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                continue;
            }

            EnqueueWindow(host, ctx, snapshot, runId, commit, incomplete: true, time);
        }
    }

    public static void EnqueueWindow(
        QaLifeReviewHost host,
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        string runId,
        string commit,
        bool incomplete,
        TimeProvider time)
    {
        DateTimeOffset now = time.GetUtcNow();
        var digest = ctx.LifeReview.CloseWindow(snapshot, now, forceIncomplete: incomplete);
        var request = new QaLifeReviewRequest
        {
            RunId = runId,
            Commit = commit,
            Scenario = ctx.Scenario.Name,
            Seed = ctx.Scenario.Seed,
            BotId = ctx.Bot.BotId,
            Digest = digest,
            EndSnapshot = QaSupervisorSnapshotBuilder.Build(ctx, snapshot),
            HighSignalEvents = ctx.HighSignal.Snapshot()
        };
        host.TryEnqueue(request);
        ctx.LifeReview.EnsureWindowOpen(ctx, snapshot, now);
    }
}
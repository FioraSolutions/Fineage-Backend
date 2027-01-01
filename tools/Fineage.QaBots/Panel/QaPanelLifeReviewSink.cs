using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots.Panel;

public sealed class QaPanelLifeReviewSink
{
    readonly QaPanelEventFeed _feed;

    public QaPanelLifeReviewSink(QaPanelEventFeed feed) => _feed = feed;

    public async Task WriteAsync(QaLifeReviewDocument document, CancellationToken ct)
    {
        _feed.RecordLifeReview(new QaPanelLifeReviewEntry(
            document.Request.Digest.WindowEndedAt,
            document.Request.BotId,
            document.Response.Verdict,
            document.Response.Summary,
            document.Response.Suspicious));
        await Task.CompletedTask;
    }
}
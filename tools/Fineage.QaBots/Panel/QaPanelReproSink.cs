using Fineage.QaBots.Supervisor;

namespace Fineage.QaBots.Panel;

public sealed class QaPanelReproSink : IQaSupervisorReproWriter
{
    readonly QaPanelEventFeed _feed;

    public QaPanelReproSink(QaPanelEventFeed feed) => _feed = feed;

    public Task<string?> TryWriteAsync(QaSupervisorReproDocument document, CancellationToken cancellationToken)
    {
        _feed.RecordDecision(new QaPanelSupervisorDecisionEntry(
            At: DateTimeOffset.UtcNow,
            BotId: document.Request.BotId,
            Classification: document.Classification,
            Summary: document.Summary,
            Source: document.Response.Source,
            TriggerCode: document.Request.Trigger.Code));
        return Task.FromResult<string?>(null);
    }
}
namespace Fineage.QaBots.Panel;

public sealed record QaPanelSupervisorDecisionEntry(
    DateTimeOffset At,
    int BotId,
    string Classification,
    string Summary,
    string Source,
    string TriggerCode);

public sealed record QaPanelLifeReviewEntry(
    DateTimeOffset At,
    int BotId,
    string Verdict,
    string Summary,
    bool Suspicious);

public sealed class QaPanelEventFeed
{
    readonly QaRingBuffer<QaPanelSupervisorDecisionEntry> _decisions;
    readonly QaRingBuffer<QaPanelLifeReviewEntry> _lifeReviews;

    public QaPanelEventFeed(int capacity = 128)
    {
        _decisions = new QaRingBuffer<QaPanelSupervisorDecisionEntry>(capacity);
        _lifeReviews = new QaRingBuffer<QaPanelLifeReviewEntry>(capacity);
    }

    public void RecordDecision(QaPanelSupervisorDecisionEntry entry) => _decisions.Add(entry);

    public void RecordLifeReview(QaPanelLifeReviewEntry entry) => _lifeReviews.Add(entry);

    public IReadOnlyList<QaPanelSupervisorDecisionEntry> RecentDecisions() => _decisions.Snapshot();

    public IReadOnlyList<QaPanelLifeReviewEntry> RecentLifeReviews() => _lifeReviews.Snapshot();
}
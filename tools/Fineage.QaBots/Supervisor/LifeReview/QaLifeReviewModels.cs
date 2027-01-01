using Fineage.QaBots.Sdk;
using QaSupervisorSnapshot = Fineage.QaBots.Supervisor.QaSupervisorSnapshot;

namespace Fineage.QaBots.Supervisor.LifeReview;

public sealed class QaLifeReviewRequest
{
    public int SchemaVersion { get; init; } = 1;
    public string Kind { get; init; } = "life_review";
    public required string RunId { get; init; }
    public required string Commit { get; init; }
    public required string Scenario { get; init; }
    public required int Seed { get; init; }
    public required int BotId { get; init; }
    public required QaLifeReviewDigest Digest { get; init; }
    public required QaSupervisorSnapshot EndSnapshot { get; init; }
    public required IReadOnlyList<QaHighSignalEntry> HighSignalEvents { get; init; }
}

public sealed record QaLifeReviewDigest(
    DateTimeOffset WindowStartedAt,
    DateTimeOffset WindowEndedAt,
    bool IncompleteWindow,
    int LevelAtStart,
    int LevelAtEnd,
    int LevelUps,
    long NetExpDelta,
    double ExpPerHour,
    long AdenaDelta,
    int Deaths,
    int Relogs,
    IReadOnlyList<string> ZonesVisited,
    string CurrentLocation,
    TimeSpan IdleOrStuckSeconds,
    int ConsumableBurnEstimate,
    bool HuntExpected,
    TimeSpan HuntActiveSeconds,
    bool CatalogReferenced,
    string? CatalogError);

public sealed class QaLifeReviewResponse
{
    public int SchemaVersion { get; init; } = 1;
    public required string Verdict { get; init; }
    public required string Summary { get; init; }
    public bool Suspicious { get; init; }
}

public sealed class QaLifeReviewDocument
{
    public int SchemaVersion { get; init; } = 1;
    public required string ReviewKey { get; init; }
    public required QaLifeReviewRequest Request { get; init; }
    public required QaLifeReviewResponse Response { get; init; }
}

public sealed record QaLifeReviewRunSummary(int ReviewsWritten, int SuspiciousReviews, int UnfinishedEvaluations);
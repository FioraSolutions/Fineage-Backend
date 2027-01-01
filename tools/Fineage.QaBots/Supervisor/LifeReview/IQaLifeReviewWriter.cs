namespace Fineage.QaBots.Supervisor.LifeReview;

public interface IQaLifeReviewWriter
{
    int FileCount { get; }
    Task<string> WriteAsync(QaLifeReviewDocument document, CancellationToken ct);
}
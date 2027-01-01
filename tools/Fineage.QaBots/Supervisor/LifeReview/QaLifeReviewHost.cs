using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Supervisor.LifeReview;

public sealed class QaLifeReviewHost
{
    public static readonly TimeSpan DefaultDrainBudget = TimeSpan.FromSeconds(8);

    readonly IQaLifeReviewWriter _reviewWriter;
    readonly QaReproReportWriter? _suspiciousReproWriter;
    readonly List<Task> _inFlight = [];
    readonly object _gate = new();
    int _unfinishedCount;
    int _reviewsWritten;
    int _suspiciousReviews;

    public QaLifeReviewHost(IQaLifeReviewWriter reviewWriter, QaReproReportWriter? suspiciousReproWriter)
    {
        _reviewWriter = reviewWriter;
        _suspiciousReproWriter = suspiciousReproWriter;
    }

    public int ReviewsWritten => _reviewsWritten;
    public int SuspiciousReviews => _suspiciousReviews;
    public int UnfinishedEvaluationCount => Volatile.Read(ref _unfinishedCount);

    public void TryEnqueue(QaLifeReviewRequest request)
    {
        Interlocked.Increment(ref _unfinishedCount);
        Task task = Task.Run(() => RunEvaluationAsync(request, CancellationToken.None));
        lock (_gate)
            _inFlight.Add(task);
    }

    async Task RunEvaluationAsync(QaLifeReviewRequest request, CancellationToken ct)
    {
        try
        {
            QaLifeReviewResponse response = OfflineLifeReviewEvaluator.Evaluate(request);
            var document = new QaLifeReviewDocument
            {
                ReviewKey = $"LifeReview|b{request.BotId}|{request.Digest.WindowStartedAt:O}",
                Request = request,
                Response = response
            };
            await _reviewWriter.WriteAsync(document, ct).ConfigureAwait(false);
            Interlocked.Increment(ref _reviewsWritten);
            if (response.Suspicious)
            {
                Interlocked.Increment(ref _suspiciousReviews);
                await TryWriteSuspiciousReproAsync(request, response, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[qa-life-review] bot {request.BotId} evaluation failed: {ex.Message}");
        }
        finally
        {
            Interlocked.Decrement(ref _unfinishedCount);
        }
    }

    async Task TryWriteSuspiciousReproAsync(
        QaLifeReviewRequest request,
        QaLifeReviewResponse response,
        CancellationToken ct)
    {
        if (_suspiciousReproWriter is null)
            return;

        string dedup = $"LifeReview|{response.Verdict}|b{request.BotId}|{request.Digest.WindowStartedAt:O}";
        var anomalyShaped = new QaSupervisorReproDocument
        {
            DedupKey = dedup,
            Classification = response.Verdict,
            Summary = response.Summary,
            Request = new QaSupervisorAnomalyRequest
            {
                Kind = "life_review",
                RunId = request.RunId,
                Commit = request.Commit,
                Scenario = request.Scenario,
                Seed = request.Seed,
                BotId = request.BotId,
                Trigger = new QaSupervisorTrigger(
                    response.Verdict,
                    response.Summary,
                    request.Digest.WindowEndedAt),
                Snapshot = request.EndSnapshot,
                HighSignalEvents = request.HighSignalEvents,
                ProtocolTrace = []
            },
            Response = new QaSupervisorResponse
            {
                Classification = response.Verdict,
                Summary = response.Summary,
                ReproHints = [],
                Source = "offline"
            },
            HighSignalEvents = request.HighSignalEvents,
            ProtocolTrace = []
        };

        await _suspiciousReproWriter.TryWriteAsync(anomalyShaped, ct).ConfigureAwait(false);
    }

    public async Task DrainAsync(TimeSpan budget, CancellationToken ct)
    {
        Task[] tasks;
        lock (_gate)
            tasks = _inFlight.ToArray();

        if (tasks.Length == 0)
            return;

        using var drain = CancellationTokenSource.CreateLinkedTokenSource(ct);
        drain.CancelAfter(budget);
        try
        {
            await Task.WhenAll(tasks).WaitAsync(drain.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (drain.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            /* bounded drain */
        }
    }
}
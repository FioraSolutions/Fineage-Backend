namespace Fineage.QaBots.Supervisor;

public sealed class QaSupervisorHost
{
    public static readonly TimeSpan DefaultDrainBudget = TimeSpan.FromSeconds(8);

    readonly IAiSupervisor _supervisor;
    readonly QaReproReportWriter? _reproWriter;
    readonly QaSupervisorRateLimiter _rateLimiter;
    readonly QaSupervisorMode _mode;
    readonly object _dedupGate = new();
    readonly HashSet<string> _dedupKeys = new(StringComparer.Ordinal);
    readonly List<Task> _inFlight = [];
    int _unfinishedCount;
    int _mergedCount;
    int _distinctFindings;

    public QaSupervisorHost(
        QaSupervisorMode mode,
        IAiSupervisor supervisor,
        QaReproReportWriter? reproWriter,
        QaSupervisorRateLimiter? rateLimiter = null)
    {
        _mode = mode;
        _supervisor = supervisor;
        _reproWriter = reproWriter;
        _rateLimiter = rateLimiter ?? new QaSupervisorRateLimiter();
    }

    public int DistinctFindingCount => _distinctFindings;
    public int MergedDuplicateCount => _mergedCount;
    public int SuppressedExternalCallCount => _rateLimiter.SuppressedExternalCallCount;
    public int UnfinishedEvaluationCount => Volatile.Read(ref _unfinishedCount);

    public void TryEnqueueDistinct(QaSupervisorAnomalyRequest request, string dedupKey)
    {
        if (_mode == QaSupervisorMode.Disabled)
            return;

        lock (_dedupGate)
        {
            if (!_dedupKeys.Add(dedupKey))
            {
                _mergedCount++;
                return;
            }

            _distinctFindings++;
        }

        Interlocked.Increment(ref _unfinishedCount);
        Task task = Task.Run(() => RunEvaluationAsync(request, dedupKey, CancellationToken.None));
        lock (_dedupGate)
            _inFlight.Add(task);
    }

    async Task RunEvaluationAsync(QaSupervisorAnomalyRequest request, string dedupKey, CancellationToken ct)
    {
        try
        {
            QaSupervisorResponse response;
            if (!_rateLimiter.TryAcquireExternalCall())
            {
                _rateLimiter.NoteSuppressedExternalCall();
                response = new QaSupervisorResponse
                {
                    Classification = "inconclusive",
                    Summary = "external supervisor call suppressed by rate limiter"
                };
            }
            else
            {
                try
                {
                    response = await _supervisor.EvaluateAnomalyAsync(request, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[qa-supervisor] bot {request.BotId} evaluation failed: {ex.Message}");
                    response = new QaSupervisorResponse
                    {
                        Classification = "inconclusive",
                        Summary = "supervisor evaluation threw; logged to stderr."
                    };
                }
            }

            if (_reproWriter is null)
                return;

            var document = new QaSupervisorReproDocument
            {
                DedupKey = dedupKey,
                Classification = response.Classification,
                Summary = response.Summary,
                Request = request,
                Response = response,
                HighSignalEvents = request.HighSignalEvents,
                ProtocolTrace = request.ProtocolTrace
            };

            await _reproWriter.TryWriteAsync(document, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[qa-supervisor] repro write failed for bot {request.BotId}: {ex.Message}");
        }
        finally
        {
            Interlocked.Decrement(ref _unfinishedCount);
        }
    }

    public async Task DrainAsync(TimeSpan budget, CancellationToken ct)
    {
        Task[] tasks;
        lock (_dedupGate)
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
            // bounded drain elapsed — UnfinishedEvaluationCount may be > 0
        }
    }
}
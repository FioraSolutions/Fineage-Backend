namespace Fineage.QaBots.Supervisor;

public sealed class QaSupervisorHost : IAsyncDisposable
{
    public static readonly TimeSpan DefaultDrainBudget = TimeSpan.FromSeconds(8);
    public const int MaxConcurrentEvaluations = 2;
    const int WorkerCount = MaxConcurrentEvaluations;

    readonly IAiSupervisor _supervisor;
    readonly QaReproReportWriter? _reproWriter;
    readonly QaSupervisorRateLimiter _rateLimiter;
    readonly QaSupervisorMode _mode;
    readonly QaSupervisorWorkQueue _queue = new();
    readonly CancellationTokenSource _runLifetime = new();
    readonly SemaphoreSlim _dispatchWake = new(0);
    readonly SemaphoreSlim _concurrentEvaluations = new(MaxConcurrentEvaluations, MaxConcurrentEvaluations);
    readonly Task[] _workers;
    readonly object _dedupGate = new();
    readonly HashSet<string> _dedupKeys = new(StringComparer.Ordinal);
    readonly List<Task> _inFlight = [];
    int _unfinishedCount;
    int _mergedCount;
    int _distinctFindings;
    int _canceledInFlight;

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
        _workers = new Task[WorkerCount];
        for (int i = 0; i < WorkerCount; i++)
            _workers[i] = Task.Run(WorkerLoopAsync);
    }

    public int DistinctFindingCount => _distinctFindings;
    public int MergedDuplicateCount => _mergedCount;
    public int SuppressedExternalCallCount => _rateLimiter.SuppressedExternalCallCount;
    public int UnfinishedEvaluationCount => Volatile.Read(ref _unfinishedCount);
    public int CanceledInFlightCount => Volatile.Read(ref _canceledInFlight);
    public int ExternalCallsStarted => _rateLimiter.ExternalCallsStarted;
    public int ExternalCallsCompleted => _rateLimiter.ExternalCallsCompleted;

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
        _queue.Enqueue(request, dedupKey);
        _dispatchWake.Release();
    }

    async Task WorkerLoopAsync()
    {
        try
        {
            while (true)
            {
                if (_runLifetime.IsCancellationRequested && _queue.PendingCount == 0)
                    break;

                if (!_queue.TryDequeue(out QaSupervisorWorkItem work))
                {
                    try
                    {
                        await _dispatchWake.WaitAsync(_runLifetime.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        if (_queue.PendingCount == 0)
                            break;
                    }

                    continue;
                }

                await _concurrentEvaluations.WaitAsync(_runLifetime.Token).ConfigureAwait(false);
                try
                {
                    Task eval = RunEvaluationAsync(work.Request, work.DedupKey, _runLifetime.Token);
                    lock (_dedupGate)
                        _inFlight.Add(eval);
                    await eval.ConfigureAwait(false);
                }
                finally
                {
                    _concurrentEvaluations.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            /* drain */
        }
    }

    async Task RunEvaluationAsync(QaSupervisorAnomalyRequest request, string dedupKey, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            QaSupervisorResponse response;
            try
            {
                response = await _supervisor.EvaluateAnomalyAsync(request, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref _canceledInFlight);
                throw;
            }
            catch (Exception ex)
            {
                string safe = QaSupervisorHttpSecrets.SanitizeForLog(
                    ex.Message,
                    bearerToken: "",
                    endpoint: null);
                Console.Error.WriteLine($"[qa-supervisor] bot {request.BotId} evaluation failed: {safe}");
                response = new QaSupervisorResponse
                {
                    Classification = "inconclusive",
                    Summary = "supervisor evaluation threw; logged to stderr.",
                    Source = "offline_fallback"
                };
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

            await _reproWriter.TryWriteAsync(document, CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _canceledInFlight);
        }
        catch (Exception ex)
        {
            string safe = QaSupervisorHttpSecrets.SanitizeForLog(ex.Message, "", null);
            Console.Error.WriteLine($"[qa-supervisor] repro write failed for bot {request.BotId}: {safe}");
        }
        finally
        {
            Interlocked.Decrement(ref _unfinishedCount);
        }
    }

    public async Task DrainAsync(TimeSpan budget, CancellationToken ct)
    {
        using var drain = CancellationTokenSource.CreateLinkedTokenSource(ct);
        drain.CancelAfter(budget);
        try
        {
            while (Volatile.Read(ref _unfinishedCount) > 0)
                await Task.Delay(25, drain.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (drain.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            await _runLifetime.CancelAsync().ConfigureAwait(false);
            for (int i = 0; i < WorkerCount * 2; i++)
                _dispatchWake.Release();

            int abandoned = _queue.AbandonPending();
            if (abandoned > 0)
            {
                Interlocked.Add(ref _canceledInFlight, abandoned);
                Interlocked.Add(ref _unfinishedCount, -abandoned);
            }

            try
            {
                await Task.WhenAll(_workers).WaitAsync(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            }
            catch
            {
                /* best-effort worker shutdown */
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        _runLifetime.Dispose();
        _dispatchWake.Dispose();
        _concurrentEvaluations.Dispose();
        return ValueTask.CompletedTask;
    }
}
namespace Fineage.QaBots.Supervisor;

/// <summary>Offline heuristics plus optional HTTP opinion; oracle proofs never defer to AI.</summary>
public sealed class HybridHttpOfflineSupervisor : IAiSupervisor, IDisposable
{
    readonly OfflineHeuristicSupervisor _offline;
    readonly HttpAiSupervisor _http;
    readonly IQaSupervisorRateLimiter _rateLimiter;

    public HybridHttpOfflineSupervisor(
        QaSupervisorHttpSettings settings,
        IQaSupervisorRateLimiter rateLimiter,
        HttpClient? httpClient = null)
        : this(new OfflineHeuristicSupervisor(), new HttpAiSupervisor(settings, httpClient), rateLimiter)
    {
    }

    internal HybridHttpOfflineSupervisor(
        OfflineHeuristicSupervisor offline,
        HttpAiSupervisor http,
        IQaSupervisorRateLimiter rateLimiter)
    {
        _offline = offline;
        _http = http;
        _rateLimiter = rateLimiter;
    }

    public async ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(
        QaSupervisorAnomalyRequest request,
        CancellationToken ct)
    {
        QaSupervisorResponse offline = await _offline.EvaluateAnomalyAsync(request, ct).ConfigureAwait(false);
        bool oracleProven = QaSupervisorClassificationPolicy.IsProvenOracleMismatch(request);

        if (oracleProven)
            return offline;

        if (!_rateLimiter.TryAcquireExternalCall())
        {
            _rateLimiter.NoteSuppressedExternalCall();
            return offline;
        }

        try
        {
            var http = await _http.EvaluateAnomalyAsync(request, ct).ConfigureAwait(false);
            if (!QaSupervisorHttpResponseGuard.TryAcceptAiFields(http, out QaSupervisorResponse safeHttp))
            {
                Console.Error.WriteLine(
                    $"[qa-supervisor] bot {request.BotId}: AI supervisor text rejected by artifact guard; keeping offline result.");
                return OfflineFallback(offline);
            }

            string merged = QaSupervisorClassificationPolicy.MergeClassification(
                offline.Classification,
                safeHttp.Classification,
                oracleProven);
            string summary = merged == safeHttp.Classification
                ? safeHttp.Summary
                : $"{safeHttp.Summary} (merged classification: {merged}; AI-only server_bug ignored)";

            return new QaSupervisorResponse
            {
                Classification = merged,
                Summary = summary,
                ReproHints = safeHttp.ReproHints.Count > 0 ? safeHttp.ReproHints : offline.ReproHints,
                Source = "http"
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            string safe = QaSupervisorHttpSecrets.SanitizeForLog("supervisor HTTP call timed out.", "", null);
            Console.Error.WriteLine($"[qa-supervisor] bot {request.BotId} HTTP failed: {safe}");
            return OfflineFallback(offline);
        }
        catch (Exception ex)
        {
            string safe = QaSupervisorHttpSecrets.SanitizeForLog(ex.Message, bearerToken: "", endpoint: null);
            Console.Error.WriteLine($"[qa-supervisor] bot {request.BotId} HTTP failed: {safe}");
            return OfflineFallback(offline);
        }
        finally
        {
            _rateLimiter.NoteExternalCallCompleted();
        }
    }

    static QaSupervisorResponse OfflineFallback(QaSupervisorResponse offline) =>
        new()
        {
            Classification = offline.Classification,
            Summary = offline.Summary,
            ReproHints = offline.ReproHints,
            Source = "offline_fallback"
        };

    public void Dispose() => _http.Dispose();
}
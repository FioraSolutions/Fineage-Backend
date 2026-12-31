namespace Fineage.QaBots.Supervisor;

/// <summary>Offline heuristics plus optional HTTP opinion; oracle proofs never defer to AI.</summary>
public sealed class HybridHttpOfflineSupervisor : IAiSupervisor, IDisposable
{
    readonly OfflineHeuristicSupervisor _offline;
    readonly HttpAiSupervisor _http;
    readonly QaSupervisorRateLimiter _rateLimiter;

    public HybridHttpOfflineSupervisor(
        QaSupervisorHttpSettings settings,
        QaSupervisorRateLimiter rateLimiter,
        HttpClient? httpClient = null)
        : this(new OfflineHeuristicSupervisor(), new HttpAiSupervisor(settings, httpClient), rateLimiter)
    {
    }

    internal HybridHttpOfflineSupervisor(
        OfflineHeuristicSupervisor offline,
        HttpAiSupervisor http,
        QaSupervisorRateLimiter rateLimiter)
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
            string merged = QaSupervisorClassificationPolicy.MergeClassification(
                offline.Classification,
                http.Classification,
                oracleProven);
            string summary = merged == http.Classification
                ? http.Summary
                : $"{http.Summary} (merged classification: {merged}; AI-only server_bug ignored)";
            if (oracleProven)
                summary = offline.Summary;

            return new QaSupervisorResponse
            {
                Classification = merged,
                Summary = summary,
                ReproHints = http.ReproHints.Count > 0 ? http.ReproHints : offline.ReproHints,
                Source = "http"
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return new QaSupervisorResponse
            {
                Classification = offline.Classification,
                Summary = offline.Summary,
                ReproHints = offline.ReproHints,
                Source = "offline_fallback"
            };
        }
    }

    public void Dispose() => _http.Dispose();
}
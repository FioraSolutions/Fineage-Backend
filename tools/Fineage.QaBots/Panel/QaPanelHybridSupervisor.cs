using Fineage.QaBots.Supervisor;

namespace Fineage.QaBots.Panel;

/// <summary>Offline heuristics with optional OpenAI-compatible HTTP opinion for the panel orchestrator.</summary>
public sealed class QaPanelHybridSupervisor : IAiSupervisor, IDisposable
{
    readonly OfflineHeuristicSupervisor _offline = new();
    readonly OpenAiCompatibleHttpSupervisor? _http;
    readonly QaPanelSupervisorRateLimiter _rateLimiter;

    public QaPanelHybridSupervisor(
        OpenAiCompatibleHttpSupervisor? http,
        QaPanelSupervisorRateLimiter rateLimiter)
    {
        _http = http;
        _rateLimiter = rateLimiter;
    }

    public async ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(
        QaSupervisorAnomalyRequest request,
        CancellationToken ct)
    {
        QaSupervisorResponse offline = await _offline.EvaluateAnomalyAsync(request, ct).ConfigureAwait(false);
        bool oracleProven = QaSupervisorClassificationPolicy.IsProvenOracleMismatch(request);
        if (oracleProven || _http is null)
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
                return OfflineTag(offline);

            string merged = QaSupervisorClassificationPolicy.MergeClassification(
                offline.Classification,
                safeHttp.Classification,
                oracleProven);
            string summary = merged == safeHttp.Classification
                ? safeHttp.Summary
                : $"{safeHttp.Summary} (merged classification: {merged}; AI-only server_bug ignored)";

            _rateLimiter.NoteExternalCallCompleted();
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
        catch (Exception ex)
        {
            string safe = QaSupervisorHttpSecrets.SanitizeForLog(ex.Message, "", null);
            Console.Error.WriteLine($"[qa-panel-supervisor] bot {request.BotId} HTTP failed: {safe}");
            _rateLimiter.NoteExternalCallCompleted();
            return OfflineTag(offline);
        }
    }

    static QaSupervisorResponse OfflineTag(QaSupervisorResponse offline) =>
        new()
        {
            Classification = offline.Classification,
            Summary = offline.Summary,
            ReproHints = offline.ReproHints,
            Source = "offline_fallback"
        };

    public void Dispose() => _http?.Dispose();
}
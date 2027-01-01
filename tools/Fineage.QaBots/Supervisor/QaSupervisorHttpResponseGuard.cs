using System.Text.Json;

namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorHttpResponseGuard
{
    public const int MaxSummaryLength = 2_000;
    public const int MaxReproHintLength = 200;
    public const int MaxReproHints = 32;

    /// <summary>Returns true when AI fields are safe to merge; false when they must be discarded (offline kept).</summary>
    public static bool TryAcceptAiFields(QaSupervisorResponse http, out QaSupervisorResponse accepted)
    {
        string summary = http.Summary;
        if (summary.Length > MaxSummaryLength)
            summary = summary[..MaxSummaryLength];

        IReadOnlyList<string> hints = http.ReproHints
            .Take(MaxReproHints)
            .Select(h => h.Length > MaxReproHintLength ? h[..MaxReproHintLength] : h)
            .ToList();

        accepted = new QaSupervisorResponse
        {
            Classification = http.Classification,
            Summary = summary,
            ReproHints = hints,
            Source = http.Source
        };

        string probe = JsonSerializer.Serialize(new
        {
            classification = accepted.Classification,
            summary = accepted.Summary,
            reproHints = accepted.ReproHints
        });

        try
        {
            QaSupervisorArtifactGuard.ThrowIfForbiddenContent(probe);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
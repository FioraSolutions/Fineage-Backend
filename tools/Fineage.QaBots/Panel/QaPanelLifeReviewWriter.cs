using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Supervisor;
using Fineage.QaBots.Supervisor.LifeReview;
namespace Fineage.QaBots.Panel;

/// <summary>Persists life reviews in-memory for the panel feed (no on-disk artifacts).</summary>
public sealed class QaPanelLifeReviewWriter : IQaLifeReviewWriter
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    readonly QaPanelLifeReviewSink _sink;

    public QaPanelLifeReviewWriter(QaPanelLifeReviewSink sink) => _sink = sink;

    public int FileCount => 0;

    public async Task<string> WriteAsync(QaLifeReviewDocument document, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(document, JsonOptions);
        QaSupervisorArtifactGuard.ThrowIfForbiddenContent(json);
        if (QaSecretRedactor.ContainsForbiddenSecret(json))
            throw new InvalidOperationException("refusing to write secrets into supervisor life review feed.");

        await _sink.WriteAsync(document, ct).ConfigureAwait(false);
        byte[] payload = Encoding.UTF8.GetBytes(json);
        return Convert.ToHexString(SHA256.HashData(payload))[..12];
    }
}
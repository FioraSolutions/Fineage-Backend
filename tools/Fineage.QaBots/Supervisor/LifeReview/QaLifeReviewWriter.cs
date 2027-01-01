using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fineage.QaBots.Reporting;

namespace Fineage.QaBots.Supervisor.LifeReview;

public sealed class QaLifeReviewWriter : IQaLifeReviewWriter
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    readonly string _directory;
    readonly object _gate = new();
    int _fileCount;

    public QaLifeReviewWriter(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(_directory);
    }

    public int FileCount
    {
        get
        {
            lock (_gate)
                return _fileCount;
        }
    }

    public async Task<string> WriteAsync(QaLifeReviewDocument document, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(document, JsonOptions);
        QaSupervisorArtifactGuard.ThrowIfForbiddenContent(json);
        if (QaSecretRedactor.ContainsForbiddenSecret(json))
            throw new InvalidOperationException("refusing to write secrets into supervisor life review file.");

        byte[] payload = Encoding.UTF8.GetBytes(json);
        string hash = Convert.ToHexString(SHA256.HashData(payload))[..12].ToLowerInvariant();
        string fileName =
            $"qa-life-review-b{document.Request.BotId}-w{document.Request.Digest.WindowStartedAt:yyyyMMddHHmmss}-{hash}.json";
        string finalPath = Path.Combine(_directory, fileName);
        string tempPath = finalPath + ".tmp-" + Guid.NewGuid().ToString("N");
        await File.WriteAllBytesAsync(tempPath, payload, ct).ConfigureAwait(false);
        File.Move(tempPath, finalPath, overwrite: false);
        lock (_gate)
            _fileCount++;
        return finalPath;
    }
}
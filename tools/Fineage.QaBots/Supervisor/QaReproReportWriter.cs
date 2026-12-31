using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fineage.QaBots.Reporting;

namespace Fineage.QaBots.Supervisor;

public sealed class QaReproReportWriter : IQaSupervisorReproWriter
{
    public const int DefaultMaxFilesPerRun = 256;
    public const long DefaultMaxTotalBytesPerRun = 48L * 1024 * 1024;

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    readonly string _directory;
    readonly int _maxFiles;
    readonly long _maxBytes;
    readonly object _gate = new();
    int _fileCount;
    long _totalBytes;

    public QaReproReportWriter(string directory, int maxFiles = DefaultMaxFilesPerRun, long maxBytes = DefaultMaxTotalBytesPerRun)
    {
        _directory = directory;
        _maxFiles = maxFiles;
        _maxBytes = maxBytes;
        Directory.CreateDirectory(_directory);
    }

    public async Task<string?> TryWriteAsync(QaSupervisorReproDocument document, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(document, JsonOptions);
        QaSupervisorArtifactGuard.ThrowIfForbiddenContent(json);
        if (QaSecretRedactor.ContainsForbiddenSecret(json))
            throw new InvalidOperationException("refusing to write secrets into supervisor repro file.");

        byte[] payload = Encoding.UTF8.GetBytes(json);
        lock (_gate)
        {
            if (_fileCount >= _maxFiles || _totalBytes + payload.Length > _maxBytes)
                return null;
        }

        string hash = Convert.ToHexString(SHA256.HashData(payload))[..12].ToLowerInvariant();
        string safeKey = Sanitize(document.DedupKey);
        string fileName = $"qa-repro-b{document.Request.BotId}-{safeKey}-{hash}.json";
        string finalPath = Path.Combine(_directory, fileName);
        string tempPath = finalPath + ".tmp-" + Guid.NewGuid().ToString("N");

        await File.WriteAllBytesAsync(tempPath, payload, ct).ConfigureAwait(false);
        File.Move(tempPath, finalPath, overwrite: false);

        lock (_gate)
        {
            _fileCount++;
            _totalBytes += payload.Length;
        }

        return finalPath;
    }

    public (int FileCount, long TotalBytes) Usage
    {
        get
        {
            lock (_gate)
                return (_fileCount, _totalBytes);
        }
    }

    static string Sanitize(string dedupKey)
    {
        var chars = dedupKey.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray();
        string s = new string(chars);
        return s.Length > 32 ? s[..32] : s;
    }
}
using System.Text.Json;

namespace Fineage.QaBots.Supervisor;

public sealed class RecordingAiSupervisor : IAiSupervisor
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    readonly IAiSupervisor _inner;
    readonly string _recordingDir;

    public RecordingAiSupervisor(IAiSupervisor inner, string recordingDir)
    {
        _inner = inner;
        _recordingDir = recordingDir;
        Directory.CreateDirectory(_recordingDir);
    }

    public async ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(
        QaSupervisorAnomalyRequest request,
        CancellationToken ct)
    {
        var response = await _inner.EvaluateAnomalyAsync(request, ct).ConfigureAwait(false);
        string payload = JsonSerializer.Serialize(new { request, response }, JsonOptions);
        QaSupervisorArtifactGuard.ThrowIfForbiddenContent(payload);
        string file = Path.Combine(_recordingDir, $"recording-b{request.BotId}-{Guid.NewGuid():N}.json");
        string temp = file + ".tmp";
        await File.WriteAllTextAsync(temp, payload, ct).ConfigureAwait(false);
        File.Move(temp, file, overwrite: false);
        return response;
    }
}
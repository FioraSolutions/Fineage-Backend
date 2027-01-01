namespace Fineage.QaBots.Director;

public sealed class OfflineQaLlmDirector : IQaLlmDirector
{
    public ValueTask<string?> RequestGoalJsonAsync(string compactUserJson, CancellationToken ct) =>
        ValueTask.FromResult<string?>(null);
}
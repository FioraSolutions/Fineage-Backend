namespace Fineage.QaBots.Director;

public interface IQaLlmDirector
{
    ValueTask<string?> RequestGoalJsonAsync(string compactUserJson, CancellationToken ct);
}
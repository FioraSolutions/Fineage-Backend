namespace Fineage.Game.AntiBot;

/// <summary>Read-only scored view for admin queries.</summary>
public sealed record BotSuspicionSnapshot(
    int CharacterObjectId,
    string Account,
    int Score,
    IReadOnlyList<BotSuspicionReasonTag> Reasons,
    long ScoredAtUnixMs);
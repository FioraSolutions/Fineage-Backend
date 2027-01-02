namespace Fineage.Game.AntiBot;

public sealed record BotSuspicionSessionStats(
    int RecordedActionCount,
    long ContinuousActiveMilliseconds,
    int InstantSpawnReactionHits,
    int MultiboxSyncHits);
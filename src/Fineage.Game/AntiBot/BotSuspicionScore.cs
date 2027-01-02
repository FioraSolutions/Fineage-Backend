namespace Fineage.Game.AntiBot;

public readonly record struct BotSuspicionScore(int Total, IReadOnlyList<BotSuspicionReasonTag> Reasons)
{
    public static BotSuspicionScore None { get; } = new(0, Array.Empty<BotSuspicionReasonTag>());
}
namespace Fineage.Game.AntiBot;

/// <summary>Human-readable reason attached to a suspicion score.</summary>
public readonly record struct BotSuspicionReasonTag(string Id, string Label, int Points);
namespace Fineage.Game.AntiBot;

/// <summary>Combat-relevant player inputs tracked for timing and multi-box sync.</summary>
public enum BotSuspicionActionKind : byte
{
    Attack = 1,
    Skill = 2,
    Loot = 3,
    Move = 4,
}
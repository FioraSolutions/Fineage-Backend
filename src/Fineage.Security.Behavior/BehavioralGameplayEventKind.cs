namespace Fineage.Security.Behavior;

public enum BehavioralGameplayEventKind : byte
{
    SessionEnter = 1,
    SessionLeave = 2,
    MoveStart = 3,
    AttackIntent = 4,
}
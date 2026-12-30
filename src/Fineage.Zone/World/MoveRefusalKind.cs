namespace Fineage.Zone.World;

/// <summary>
/// Structured move refusal for the Net layer (<see cref="MovementPacketHandler"/>). Only
/// <see cref="Immobilized"/> and <see cref="Sitting"/> get a owner-only zero-length <c>MoveState</c>; all other
/// refusals keep <c>PositionCorrection</c>.
/// </summary>
public enum MoveRefusalKind
{
    None = 0,
    Immobilized,
    Sitting,
    Other,
}
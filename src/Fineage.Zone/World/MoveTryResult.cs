using Fineage.Protocol;

namespace Fineage.Zone.World;

public readonly record struct MoveTryResult(string? Error, MoveRefusalKind Kind)
{
    public static MoveTryResult Ok => new(null, MoveRefusalKind.None);

    public static MoveTryResult Immobilized => new(ActionProtocol.Immobilized, MoveRefusalKind.Immobilized);

    public static MoveTryResult Sitting => new(ActionProtocol.Sitting, MoveRefusalKind.Sitting);

    public static MoveTryResult Other(string code) => new(code, MoveRefusalKind.Other);

    public static MoveTryResult FromOptionalError(string? error) =>
        error == null ? Ok : Other(error);

    public static implicit operator string?(MoveTryResult result) => result.Error;

    public bool SendsZeroMoveState => Kind is MoveRefusalKind.Immobilized or MoveRefusalKind.Sitting;
}
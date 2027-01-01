namespace Fineage.QaBots.Motors;

/// <summary>Non-teleport unstuck steps before normal /unstuck.</summary>
public enum UnstuckStepKind
{
    Wait,
    AlternateWaypoint,
    AlternateTarget,
    AlternateGround,
    UnstuckCommand,
}

public sealed class UnstuckLadder
{
    int _stepIndex;

    public UnstuckStepKind NextStep() =>
        _stepIndex switch
        {
            0 => UnstuckStepKind.Wait,
            1 => UnstuckStepKind.AlternateWaypoint,
            2 => UnstuckStepKind.AlternateTarget,
            3 => UnstuckStepKind.AlternateGround,
            _ => UnstuckStepKind.UnstuckCommand,
        };

    public void Advance() => _stepIndex++;

    public void Reset() => _stepIndex = 0;

    public static (int x, int y, int z) JitterTarget(int destX, int destY, int destZ, int attempt) =>
        attempt switch
        {
            1 => (destX + MotorGeometry.GeodataCellUnits, destY, destZ),
            2 => (destX, destY + MotorGeometry.GeodataCellUnits, destZ),
            3 => (destX, destY, destZ + 32),
            _ => (destX, destY, destZ),
        };
}
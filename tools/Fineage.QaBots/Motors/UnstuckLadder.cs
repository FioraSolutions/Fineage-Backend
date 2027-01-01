namespace Fineage.QaBots.Motors;

/// <summary>Non-teleport unstuck steps before normal /unstuck.</summary>
public enum UnstuckStepKind
{
    Wait,
    AlternateWaypoint,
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
            _ => UnstuckStepKind.UnstuckCommand,
        };

    public void Advance() => _stepIndex++;

    public void Reset() => _stepIndex = 0;
}
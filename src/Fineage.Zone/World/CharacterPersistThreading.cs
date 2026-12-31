namespace Fineage.Zone.World;

/// <summary>Guards against blocking character snapshot persistence on the simulation thread.</summary>
internal static class CharacterPersistThreading
{
    public static void AssertNoBlockingWaitOnSimulationThread(bool inStep, string operation)
    {
        if (inStep)
            throw new InvalidOperationException(
                $"character persist must not block the simulation thread ({operation})");
    }
}
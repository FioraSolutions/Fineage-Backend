namespace Fineage.Zone.Tests;

/// <summary>
/// The stand boots production defaults with explicit constants: it never reads the environment, so a developer
/// shell or CI runner cannot retune these flags for the suite. A test that needs the other mode passes the value
/// explicitly (<c>trainerSpLearn: false</c> for pre-parity free-grants, <c>expertisePenalty: false</c> to turn off
/// the grade penalty) instead of writing world state or the process environment.
/// </summary>
internal static class TestHostDefaults
{
    /// <summary>Production default: <c>ExpertisePenalty=True</c> (Mobius).</summary>
    internal const bool ProductionExpertisePenalty = true;

    /// <summary>Production default: Mobius SP purchase at trainers (#1049).</summary>
    internal const bool ProductionTrainerSpLearn = true;
}

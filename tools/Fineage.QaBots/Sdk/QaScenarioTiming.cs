using Fineage.QaBots.Scenarios;

namespace Fineage.QaBots.Sdk;

/// <summary>Wall-clock caps for non-soak runs so a single step cannot outlive CI job budgets.</summary>
public static class QaScenarioTiming
{
    const int EnterWorldOverheadSeconds = 45;

    public static int WallClockSeconds(QaScenario scenario)
    {
        if (scenario.Soak)
            return scenario.EffectiveSoakDurationSeconds() + EnterWorldOverheadSeconds;

        int perStep = Math.Max(1, scenario.CommandTimeoutSeconds);
        int stepsBudget = scenario.Steps.Count * perStep + EnterWorldOverheadSeconds;
        int yamlCap = scenario.DurationSeconds > 0 ? scenario.DurationSeconds : stepsBudget;
        return Math.Min(stepsBudget, yamlCap);
    }

    public static TimeSpan StepBudget(QaScenario scenario) =>
        TimeSpan.FromSeconds(Math.Max(1, scenario.CommandTimeoutSeconds));

    public static TimeSpan AutonomousSliceBudget(QaScenario scenario)
    {
        int seconds = Math.Max(1, scenario.CommandTimeoutSeconds);
        int margin = Math.Min(12, seconds / 5);
        return TimeSpan.FromSeconds(Math.Max(15, seconds - margin));
    }
}
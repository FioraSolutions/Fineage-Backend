using Fineage.QaBots.Scenarios;

namespace Fineage.QaBots.Brain;

internal static class QaAutonomousReturnPath
{
    public static bool PreferLoadtestTeleport(QaScenario scenario) => scenario.RequireLoadtestSpawnRelocate;
}
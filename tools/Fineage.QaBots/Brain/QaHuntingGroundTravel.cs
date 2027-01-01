using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;

namespace Fineage.QaBots.Brain;

internal static class QaHuntingGroundTravel
{
    public static (int X, int Y, int Z) ResolveHuntAnchor(QaScenario scenario, QaAutonomousBrainConfig config, int playerLevel)
    {
        string? groundId = config.PreferredHuntingGroundId ?? scenario.HuntingGroundId;
        var ground = HuntingGroundSelector.SelectForLevel(playerLevel, groundId);
        return (ground.HuntAnchorX, ground.HuntAnchorY, ground.HuntAnchorZ);
    }
}
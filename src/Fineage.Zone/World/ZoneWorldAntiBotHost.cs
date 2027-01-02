using Fineage.Game.AntiBot;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Starts in-process bot-suspicion telemetry when enabled at the composition root.</summary>
    public void UseBotSuspicionTelemetryFromEnvironment()
    {
        if (!BotSuspicionSettings.IsEnabledFromEnvironment())
            return;
        UseBotSuspicionTelemetry(new BotSuspicionTelemetryHub());
    }
}
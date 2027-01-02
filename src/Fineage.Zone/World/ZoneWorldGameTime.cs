using Fineage.Net.Contract;
using Fineage.Zone.Combat;
using Fineage.Zone.DayNight;

namespace Fineage.Zone.World;

/// <summary>Mobius <c>ClientSetTime</c> fan-out through the shared <see cref="Combat.ZoneGameTime"/> clock.</summary>
public sealed partial class ZoneWorld
{
    int _lastClientSetTimeFanoutMinutes = int.MinValue;
    bool? _lastGameTimeIsNight;

    internal ClientSetTimeNetMsg BuildClientSetTimeNet(long unixMsNow) => new()
    {
        GameMinutes = _gameTime.ClientGameMinutes(unixMsNow),
        ClockSpeed = ZoneGameTime.ClientClockSpeed
    };

    /// <summary>
    /// Mobius <c>GameTimeController</c> advances every 100 ms; <c>ClientSetTime</c> resyncs when the client-minute
    /// counter moves (EnterWorld + ongoing sync for online players).
    /// </summary>
    void TickClientGameTime(long wallUnixMs)
    {
        TickGameTimeDayNight(wallUnixMs);
        int minutes = _gameTime.ClientGameMinutes(wallUnixMs);
        bool night = _gameTime.IsNight(wallUnixMs);
        bool minuteAdvanced = minutes != _lastClientSetTimeFanoutMinutes;
        bool? priorNightState = _lastGameTimeIsNight;
        bool nightFlipped = priorNightState is bool priorNight && priorNight != night;
        if (!minuteAdvanced && !nightFlipped)
            return;
        _lastClientSetTimeFanoutMinutes = minutes;
        _lastGameTimeIsNight = night;

        if (nightFlipped)
        {
            bool priorWasNight = priorNightState ?? !night;
            foreach (var player in Players())
            {
                if (player.Kind != ZoneEntityKind.Player)
                    continue;
                if (PlayerHasNightGatedPassive(player))
                    OnNightGateContextChanged(player, priorWasNight);

                if (PlayerHasShadowSenseSkill(player))
                    FanoutShadowSenseDayNightMessage(player, night);
            }
        }

        List<int> online = [];
        foreach (var player in Players())
        {
            if (player.Session is { InWorld: true })
                online.Add(player.ObjectId);
        }

        if (online.Count == 0 || NetBridge == null)
            return;

        NetBridge.FanoutClientSetTime(online, BuildClientSetTimeNet(wallUnixMs));
    }

    /// <summary>Test hook: one <c>game-time</c> simulation stage (day/night spawns, Zaken door, ClientSetTime).</summary>
    internal void AdvanceClientGameTime(long wallUnixMs)
    {
        using (_affinity.Step())
            TickClientGameTime(wallUnixMs);
    }
}
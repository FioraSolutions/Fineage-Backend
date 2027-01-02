using Fineage.Zone.Combat;
using Fineage.Zone.DayNight;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    int? _lastObservedGameHour;
    int _zakenDoorOpenGameDay = -1;

    /// <summary>aCis <c>GameTimeTaskManager</c> day/night flip and Zaken midnight door (#1734 PR7).</summary>
    void TickGameTimeDayNight(long wallUnixMs)
    {
        int hour = _gameTime.GameHour(wallUnixMs);
        int? priorHour = _lastObservedGameHour;
        _lastObservedGameHour = hour;

        if (hour == 0 && (priorHour is not int lastHour || lastHour != 0))
            ZakenMidnightDoor.TryOpenAtMidnight(this, wallUnixMs);

        bool night = _gameTime.IsNight(wallUnixMs);
        bool? priorNight = _spawnPeriodNight;
        if (priorNight is bool wasNight && wasNight != night)
            DayNightSpawnManager.NotifyChangeMode(this);
    }

    internal bool TryClaimZakenMidnightDoorOpen(long wallUnixMs)
    {
        if (_gameTime.GameHour(wallUnixMs) != 0)
            return false;
        int gameDay = _gameTime.GameDay(wallUnixMs);
        if (gameDay == _zakenDoorOpenGameDay)
            return false;
        _zakenDoorOpenGameDay = gameDay;
        return true;
    }

    internal void ScheduleZakenMidnightDoorClose(long closeAtWallMs) =>
        _doorAutoCloseAtMs[DayNightMechanicsCatalog.ZakenMidnightDoorId] = closeAtWallMs;

    internal void RefreshDayNightPeriodSpawns()
    {
        _spawnPeriodNight = IsNight;
        RefreshDayNightSpawns();
    }
}
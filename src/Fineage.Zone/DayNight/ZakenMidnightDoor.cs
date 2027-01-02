using Fineage.Zone.World;

namespace Fineage.Zone.DayNight;

/// <summary>aCis <c>Zaken</c> script: <c>DoorData.getDoor(21240006)</c> opens at IG hour 0, closes after five real minutes.</summary>
public static class ZakenMidnightDoor
{
    public static void TryOpenAtMidnight(ZoneWorld world, long wallUnixMs)
    {
        if (!world.TryClaimZakenMidnightDoorOpen(wallUnixMs))
            return;
        if (!world.TrySetDoorOpen(DayNightMechanicsCatalog.ZakenMidnightDoorId, open: true))
        {
            ZoneLog.Info($"[day-night] Zaken midnight door missing live door id={DayNightMechanicsCatalog.ZakenMidnightDoorId}");
            return;
        }

        world.ScheduleZakenMidnightDoorClose(wallUnixMs + DayNightMechanicsCatalog.ZakenMidnightDoorOpenMs);
        ZoneLog.Info($"[day-night] Zaken door {DayNightMechanicsCatalog.ZakenMidnightDoorId} opened (IG midnight)");
    }
}
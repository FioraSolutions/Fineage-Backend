namespace Fineage.Zone.DayNight;

/// <summary>aCis Interlude C6 day/night location mechanics shared constants (#1734 PR7).</summary>
public static class DayNightMechanicsCatalog
{
    /// <summary>Mobius/aCis <c>Doors.xml</c> Devil's Isle gate to Zaken (Devil_006).</summary>
    public const int ZakenMidnightDoorId = 21240006;

    /// <summary>aCis <c>Zaken</c> constructor: door closes 300000 ms after the midnight open.</summary>
    public const int ZakenMidnightDoorOpenMs = 300_000;
}
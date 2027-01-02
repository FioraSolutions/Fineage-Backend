using Fineage.Zone.Spawns;
using Fineage.Zone.World;

namespace Fineage.Zone.DayNight;

/// <summary>
/// Mobius/aCis <c>DayNightSpawnManager.notifyChangeMode</c>: swap fixed spawns whose
/// <see cref="SpawnNpcDefinition.PeriodOfDay"/> mismatches the new day/night mode.
/// </summary>
public static class DayNightSpawnManager
{
    public static void NotifyChangeMode(ZoneWorld world) => world.RefreshDayNightPeriodSpawns();
}
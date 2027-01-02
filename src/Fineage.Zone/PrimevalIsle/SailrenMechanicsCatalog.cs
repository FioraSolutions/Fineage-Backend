namespace Fineage.Zone.PrimevalIsle;

/// <summary>aCis Interlude C6 <c>Sailren</c> nest entry and wave ids (#1734 PR8).</summary>
public static class SailrenMechanicsCatalog
{
    public const int StatueNpcId = 32_109;
    public const int BossNpcId = 29_065;
    public const int VelociraptorNpcId = 22_218;
    public const int PterosaurNpcId = 22_219;
    public const int TyrannosaurusNpcId = 22_220;
    public const int GazkhItemId = 8784;

    public const int BossZoneId = 110_011;
    public const int PartyEntryRadius = 1000;

    public const int NestTeleportX = 27_734;
    public const int NestTeleportY = -6938;
    public const int NestTeleportZ = -1982;

    public const int WaveSpawnX = 27_313;
    public const int WaveSpawnY = -6766;
    public const int WaveSpawnZ = -1975;
    public const int WaveSpawnSpread = 150;

    public const int SailrenSpawnX = 27_549;
    public const int SailrenSpawnY = -6638;
    public const int SailrenSpawnZ = -2008;

    public const int VelociraptorWaveCount = 3;
    public const int FirstWaveDelayMs = 60_000;
    public const int SailrenSpawnDelayMs = 180_000;
    /// <summary>aCis BossZone InvadeTime for Sailren's Nest (30 real minutes).</summary>
    public const int FightTimeoutMs = 1_800_000;
    public const int PostBossCleanupMs = 300_000;

    public static bool IsEncounterWaveNpc(int npcId) =>
        npcId is VelociraptorNpcId or PterosaurNpcId or TyrannosaurusNpcId or BossNpcId;
}
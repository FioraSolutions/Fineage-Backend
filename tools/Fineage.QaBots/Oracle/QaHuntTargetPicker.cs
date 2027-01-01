using Fineage.LoadTest.Bot;

namespace Fineage.QaBots.Oracle;

public static class QaHuntTargetPicker
{
    public const int LevelWindowBelow = 5;
    public const int LevelWindowAbove = 3;

    static readonly object IndexGate = new();
    static AcisNpcXmlIndex? _npcIndex;

    static AcisNpcXmlIndex NpcIndex
    {
        get
        {
            lock (IndexGate)
            {
                return _npcIndex ??= new AcisNpcXmlIndex(AcisClassSkillOracle.FindRepoRoot());
            }
        }
    }

    public static bool IsSuitableMobTemplate(int templateId, int playerLevel)
    {
        if (!NpcIndex.TryGet(templateId, out AcisNpcTemplate row))
            return false;
        if (!string.Equals(row.Type, "Monster", StringComparison.OrdinalIgnoreCase))
            return false;
        return row.Level >= playerLevel - LevelWindowBelow && row.Level <= playerLevel + LevelWindowAbove;
    }

    public static HashSet<int> AllowedMobTemplates(HuntingGround ground, int playerLevel)
    {
        var allowed = new HashSet<int>();
        foreach (QaHuntingSpawnAnchorResolver.SpawnRow row in QaHuntingSpawnAnchorResolver.EnumerateSpawnRows(ground))
        {
            if (IsSuitableMobTemplate(row.NpcId, playerLevel))
                allowed.Add(row.NpcId);
        }

        foreach (int mobId in ground.MobNpcIds)
        {
            if (IsSuitableMobTemplate(mobId, playerLevel))
                allowed.Add(mobId);
        }

        return allowed;
    }

    public static bool TryPickFromObservation(
        BotObservationLog log,
        HuntingGround ground,
        int playerLevel,
        int maxRange,
        out int targetObjectId) =>
        TryPickFromObservation(log, ground, playerLevel, maxRange, excludedObjectIds: null, out targetObjectId);

    public static bool TryPickFromObservation(
        BotObservationLog log,
        HuntingGround ground,
        int playerLevel,
        int maxRange,
        IReadOnlySet<int>? excludedObjectIds,
        out int targetObjectId)
    {
        HashSet<int> allowed = AllowedMobTemplates(ground, playerLevel);
        if (allowed.Count == 0)
        {
            foreach (int mobId in ground.MobNpcIds)
                allowed.Add(mobId);
        }

        return log.TryPickAttackTarget(allowed, maxRange, excludedObjectIds, out targetObjectId);
    }
}
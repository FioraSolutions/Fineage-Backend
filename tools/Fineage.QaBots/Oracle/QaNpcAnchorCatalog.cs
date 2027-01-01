namespace Fineage.QaBots.Oracle;

/// <summary>Static NPC anchor points for QA travel when mobs are not yet in client AOI.</summary>
public static class QaNpcAnchorCatalog
{
    public static bool TryGet(int npcTemplateId, out int x, out int y, out int z)
    {
        foreach (var row in Anchors)
        {
            if (row.TemplateId == npcTemplateId)
            {
                x = row.X;
                y = row.Y;
                z = row.Z;
                return true;
            }
        }

        x = y = z = 0;
        return false;
    }

    public static bool TryGetNearest(int npcTemplateId, int fromX, int fromY, out int x, out int y, out int z)
    {
        if (QaSpawnNpcAnchorIndex.TryGetNearest(
                npcTemplateId,
                fromX,
                fromY,
                QaSpawnNpcAnchorIndex.DefaultNearestSearchMax2d,
                out x,
                out y,
                out z))
            return true;

        return TryGet(npcTemplateId, out x, out y, out z);
    }

    static readonly (int TemplateId, int X, int Y, int Z)[] Anchors =
    [
        (30004, -84204, 240403, -3720),
        (30008, -84169, 244693, -3729),
        (30009, -84108, 244604, -3728),
        (30017, -84169, 244693, -3729),
        (30019, -84108, 244604, -3728),
        (30598, -84105, 243254, -3728),
        (18342, -71338, 258271, -3104),
    ];
}
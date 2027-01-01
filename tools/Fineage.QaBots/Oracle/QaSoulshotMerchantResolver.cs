namespace Fineage.QaBots.Oracle;

public readonly record struct QaSoulshotMerchantOffer(
    int NpcTemplateId,
    int BuyListId,
    int AnchorX,
    int AnchorY,
    int AnchorZ,
    int Distance2d);

/// <summary>Picks the nearest spawn-backed merchant that sells the requested shot item (aCis buyLists).</summary>
public static class QaSoulshotMerchantResolver
{
    public const int MaxReach2d = 15_000;

    public static bool TryResolveNearest(
        int fromX,
        int fromY,
        int shotItemId,
        int maxReach2d,
        out QaSoulshotMerchantOffer offer)
    {
        offer = default;
        var oracle = new AcisShopPriceOracle(AcisClassSkillOracle.FindRepoRoot());
        QaSoulshotMerchantOffer? best = null;
        int bestDist = int.MaxValue;

        foreach (var (npcId, listId) in oracle.FindBuyOffersForItem(shotItemId))
        {
            if (!QaSpawnNpcAnchorIndex.TryGetNearest(npcId, fromX, fromY, maxReach2d, out int ax, out int ay, out int az))
                continue;

            int dist = Motors.MotorGeometry.Distance2d(fromX, fromY, ax, ay);
            if (dist >= bestDist)
                continue;

            bestDist = dist;
            best = new QaSoulshotMerchantOffer(npcId, listId, ax, ay, az, dist);
        }

        if (best is null)
            return false;

        offer = best.Value;
        return true;
    }
}
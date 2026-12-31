namespace Fineage.QaBots.Oracle;

/// <summary>Picks a <see cref="HuntingGroundCatalog"/> band for the player's level (data-only brain).</summary>
public static class HuntingGroundSelector
{
    public static HuntingGround Require(string groundId)
    {
        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (string.Equals(ground.Id, groundId, StringComparison.OrdinalIgnoreCase))
                return ground;
        }

        throw new InvalidOperationException(
            $"unknown hunting ground id '{groundId}' — valid: {string.Join(", ", HuntingGroundCatalog.All.Select(g => g.Id))}");
    }

    public static HuntingGround SelectForLevel(int playerLevel, string? preferredGroundId = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredGroundId))
            return Require(preferredGroundId);

        HuntingGround? best = null;
        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (playerLevel < ground.MinPlayerLevel || playerLevel > ground.MaxPlayerLevel)
                continue;
            if (best is null || ground.MaxPlayerLevel < best.Value.MaxPlayerLevel)
                best = ground;
        }

        if (best is null)
        {
            throw new InvalidOperationException(
                $"no HuntingGroundCatalog band covers player level {playerLevel}");
        }

        return best.Value;
    }

    public static int PrimaryMobId(HuntingGround ground)
    {
        if (ground.MobNpcIds.Count == 0)
            throw new InvalidOperationException($"hunting ground {ground.Id} has no mob npc ids");
        return ground.MobNpcIds[0];
    }
}
using Fineage.QaBots.Motors;

namespace Fineage.QaBots.Oracle;

public readonly record struct ResolvedHuntTarget(
    HuntingGround Ground,
    int MobTemplateId,
    int AnchorX,
    int AnchorY,
    int AnchorZ);

/// <summary>Picks a <see cref="HuntingGroundCatalog"/> band for the player's level (data-only brain).</summary>
public static class HuntingGroundSelector
{
    public const int PreferredGroundMaxDetour2d = 12_000;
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

    public static HuntingGround SelectNearestForPosition(
        int x,
        int y,
        int z,
        int playerLevel,
        string? preferredGroundId = null)
    {
        if (StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z)
            && playerLevel >= 1
            && playerLevel <= 5)
            return Require("ti_einhovant_outskirts");

        if (ElvenVillageExits.IsInsideElvenVillagePeace(x, y, z)
            && playerLevel >= 4
            && playerLevel <= 12)
            return Require("elven_starting");

        HuntingGround? nearest = null;
        int nearestDist = int.MaxValue;
        foreach (var ground in HuntingGroundCatalog.All)
        {
            if (playerLevel < ground.MinPlayerLevel || playerLevel > ground.MaxPlayerLevel)
                continue;
            int dist = MotorGeometry.Distance2d(x, y, ground.HuntAnchorX, ground.HuntAnchorY);
            if (dist < nearestDist)
            {
                nearestDist = dist;
                nearest = ground;
            }
        }

        if (!string.IsNullOrWhiteSpace(preferredGroundId))
        {
            var preferred = Require(preferredGroundId);
            if (playerLevel >= preferred.MinPlayerLevel && playerLevel <= preferred.MaxPlayerLevel)
            {
                int prefDist = MotorGeometry.Distance2d(x, y, preferred.HuntAnchorX, preferred.HuntAnchorY);
                if (prefDist <= nearestDist + PreferredGroundMaxDetour2d)
                    return preferred;
            }
        }

        return nearest ?? SelectForLevel(playerLevel, preferredGroundId);
    }

    public static int PrimaryMobId(HuntingGround ground)
    {
        if (ground.MobNpcIds.Count == 0)
            throw new InvalidOperationException($"hunting ground {ground.Id} has no mob npc ids");
        return ground.MobNpcIds[0];
    }

    public static ResolvedHuntTarget ResolveHuntTarget(
        int x,
        int y,
        int z,
        int playerLevel,
        string? preferredGroundId = null)
    {
        HuntingGround ground = SelectNearestForPosition(x, y, z, playerLevel, preferredGroundId);
        if (QaHuntingSpawnAnchorResolver.TryGetNearestMobSpawn(ground, x, y, out int mobId, out int ax, out int ay, out int az))
            return new ResolvedHuntTarget(ground, mobId, ax, ay, az);

        return new ResolvedHuntTarget(
            ground,
            PrimaryMobId(ground),
            ground.HuntAnchorX,
            ground.HuntAnchorY,
            ground.HuntAnchorZ);
    }
}
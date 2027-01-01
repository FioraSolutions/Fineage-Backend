using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Tests.Geo;

static class MageExitWalkAssert
{
    public static bool ProgressTowardOutdoorMob(int vx, int vy, int vz, ResolvedHuntTarget hunt)
    {
        if (!QaHuntingSpawnAnchorResolver.TryGetNearestReachableMobSpawn(
                hunt.Ground,
                vx,
                vy,
                vz,
                playerLevel: 1,
                out _,
                out int ox,
                out int oy,
                out _))
            return true;

        int before = MotorGeometry.Distance2d(vx, vy, ox, oy);
        int after = MotorGeometry.Distance2d(hunt.AnchorX, hunt.AnchorY, ox, oy);
        return after < before;
    }
}
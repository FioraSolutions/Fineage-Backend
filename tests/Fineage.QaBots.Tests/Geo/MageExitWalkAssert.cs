using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Tests.Geo;

static class MageExitWalkAssert
{
    public static bool ProgressTowardOutdoorMob(int vx, int vy, int vz, ResolvedHuntTarget hunt)
    {
        var progress = new QaPeaceZoneExitProgress();
        progress.SyncFromPosition(vx, vy, vz);

        if (StarterTempleExits.IsInsideTalkingIslandMageStarter(vx, vy, vz)
            || QaTiMageStarterPeace.Contains(vx, vy, vz))
        {
            StarterTempleExits.Waypoint door = StarterTempleExits.TalkingIslandMageStarterExit[0];
            StarterTempleExits.Waypoint outdoor = StarterTempleExits.TalkingIslandMageStarterExit[^1];
            if (progress.RequiresMageDoorFirst(vx, vy, vz)
                && hunt.AnchorX == door.X
                && hunt.AnchorY == door.Y)
                return true;

            int before = StarterTempleExits.RemainingMageStarterExitDistance2d(vx, vy, vz);
            int after = StarterTempleExits.RemainingMageStarterExitDistance2d(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ);
            if (progress.RequiresMageDoorFirst(vx, vy, vz))
                return after < before;

            int outdoorBefore = MotorGeometry.Distance2d(vx, vy, outdoor.X, outdoor.Y);
            int outdoorAfter = MotorGeometry.Distance2d(hunt.AnchorX, hunt.AnchorY, outdoor.X, outdoor.Y);
            return outdoorAfter < outdoorBefore;
        }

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

        int mobBefore = MotorGeometry.Distance2d(vx, vy, ox, oy);
        int mobAfter = MotorGeometry.Distance2d(hunt.AnchorX, hunt.AnchorY, ox, oy);
        return mobAfter < mobBefore;
    }
}
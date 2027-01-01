using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Tests.Geo;

static class MageExitWalkAssert
{
    public static bool ProgressTowardOutdoorMob(int vx, int vy, int vz, ResolvedHuntTarget hunt)
    {
        if (StarterTempleExits.IsInsideTalkingIslandMageStarter(vx, vy, vz)
            || QaTiMageStarterPeace.Contains(vx, vy, vz))
        {
            StarterTempleExits.Waypoint door = StarterTempleExits.TalkingIslandMageStarterExit[0];
            StarterTempleExits.Waypoint outdoor = StarterTempleExits.TalkingIslandMageStarterExit[^1];
            bool doorFirstExit = QaTiMageStarterPeace.Contains(vx, vy, vz)
                || StarterTempleExits.IsInsideTalkingIslandMageStarter(vx, vy, vz) && vy >= 249_850;
            if (doorFirstExit)
            {
                int before = MotorGeometry.Distance2d(vx, vy, door.X, door.Y)
                    + MotorGeometry.Distance2d(door.X, door.Y, outdoor.X, outdoor.Y);
                int after = StarterTempleExits.RemainingMageStarterExitDistance2d(hunt.AnchorX, hunt.AnchorY, hunt.AnchorZ);
                return after < before;
            }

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
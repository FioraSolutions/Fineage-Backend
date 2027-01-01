using Fineage.QaBots.Motors;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class StarterTempleMageExitTests
{
    [Fact]
    public void Mage_exit_polyline_uses_spawn_backed_coords_not_peace_corner_ping_pong()
    {
        Assert.DoesNotContain(
            StarterTempleExits.TalkingIslandMageStarterExit,
            w => w.X == -89005 && w.Y == 249980);

        Assert.Contains(
            StarterTempleExits.TalkingIslandMageStarterExit,
            w => w.X == -88576 && w.Y == 248162);
        Assert.Contains(
            StarterTempleExits.TalkingIslandMageStarterExit,
            w => w.X == -71300 && w.Y == 259500);
    }
}
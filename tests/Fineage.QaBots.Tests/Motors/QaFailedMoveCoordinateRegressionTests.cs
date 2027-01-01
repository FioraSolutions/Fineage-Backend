using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class QaFailedMoveCoordinateRegressionTests
{
    const int ExhaustedX = 45_528;
    const int ExhaustedY = 46_536;

    [Fact]
    public void Hunting_ground_selector_skips_session_exhausted_peace_exit_step()
    {
        var time = new FakeTimeProvider();
        var failed = new QaFailedMoveCoordinateIgnore();
        failed.Ignore(ExhaustedX, ExhaustedY, time);

        ResolvedHuntTarget hunt = HuntingGroundSelector.ResolveHuntTarget(
            44_595,
            47_538,
            -3_000,
            1,
            preferredGroundId: "elven_starting",
            failedMoveCoordinates: failed,
            time: time);

        Assert.False(hunt.AnchorX == ExhaustedX && hunt.AnchorY == ExhaustedY);
    }

    [Fact]
    public async Task Session_exhausted_destination_never_issues_move_to_same_xy()
    {
        var time = new FakeTimeProvider();
        var failed = new QaFailedMoveCoordinateIgnore();
        failed.Ignore(ExhaustedX, ExhaustedY, time);
        var proto = new SimulatedMotorProtocol(time, failedMoveCoordinates: failed);
        proto.SetPosition(44_595, 47_538, -3_000);
        var move = new MoveToMotor(proto);
        DateTimeOffset loopStart = time.GetUtcNow();

        for (int i = 0; i < 3; i++)
        {
            _ = await move.RunAsync(ExhaustedX, ExhaustedY, -3_000, CancellationToken.None);
            if (i < 2)
                Assert.True(time.GetUtcNow() - loopStart >= MoveToMotor.FailureBackoff * (i + 1) - TimeSpan.FromMilliseconds(50));
        }

        Assert.Equal(0, proto.Moves.Count(m => m.DestX == ExhaustedX && m.DestY == ExhaustedY));
    }
}
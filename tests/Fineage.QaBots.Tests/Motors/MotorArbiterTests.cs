using Fineage.QaBots.Motors;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class MotorArbiterTests
{
    [Fact]
    public async Task Short_move_arrives_immediately_without_move_packets()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.SetPosition(-71350, 258298, -3104);
        var motor = new MoveToMotor(proto);

        var result = await motor.RunAsync(-71352, 258296, -3104, CancellationToken.None);

        Assert.Equal(MoveResultKind.Arrived, result.Kind);
        Assert.Empty(proto.Moves);
    }

    [Fact]
    public async Task Three_leg_server_path_completes_as_arrived()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.SetPosition(0, 0, 0);
        proto.SetScriptedLegs(
        [
            new SimulatedMotorProtocol.MoveLeg(50, 0, 0),
            new SimulatedMotorProtocol.MoveLeg(100, 0, 0),
            new SimulatedMotorProtocol.MoveLeg(150, 0, 0),
        ]);
        var motor = new MoveToMotor(proto);

        for (int hop = 0; hop < 8; hop++)
        {
            var snap = proto.Observe();
            if (MotorGeometry.IsArrived(snap.X, snap.Y, snap.Z, 150, 0, 0))
                break;
            var hopResult = await motor.RunSingleHopAsync(150, 0, 0, CancellationToken.None);
            Assert.True(hopResult.Kind is MoveResultKind.Arrived or MoveResultKind.Blocked);
        }

        var end = proto.Observe();
        Assert.True(MotorGeometry.IsArrived(end.X, end.Y, end.Z, 150, 0, 0));
        Assert.NotEmpty(proto.Moves);
    }

    [Fact]
    public async Task No_server_answer_times_out_within_distance_budget_not_ninety_seconds()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.SetPosition(0, 0, 0);
        proto.SetRespondToMoves(false);
        var motor = new MoveToMotor(proto);

        var started = time.GetUtcNow();
        var result = await motor.RunAsync(200, 0, 0, CancellationToken.None);

        Assert.Equal(MoveResultKind.Blocked, result.Kind);
        double elapsed = (time.GetUtcNow() - started).TotalSeconds;
        Assert.InRange(elapsed, 4, 45);
        Assert.True(elapsed < 90);
    }

    [Fact]
    public async Task Attack_during_move_returns_interrupted()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.SetPosition(0, 0, 0);
        proto.SetRespondToMoves(false);
        var motor = new MoveToMotor(proto);
        proto.EnqueueIncomingAttack(3003);

        var result = await motor.RunAsync(5000, 0, 0, CancellationToken.None);

        Assert.Equal(MoveResultKind.Interrupted, result.Kind);
    }

    [Fact]
    public async Task Sitting_bot_stands_before_move()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.SetPosition(0, 0, 0);
        await proto.SendSitAsync(CancellationToken.None);
        Assert.True(proto.IsSitting);
        var motor = new MoveToMotor(proto);

        var result = await motor.RunAsync(200, 0, 0, CancellationToken.None);

        Assert.Equal(MoveResultKind.Arrived, result.Kind);
        Assert.False(proto.IsSitting);
        Assert.Single(proto.Moves);
    }

    [Fact]
    public async Task Concurrent_callers_are_serialized_by_arbiter()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time);
        proto.SetPosition(0, 0, 0);
        var arbiter = new MotorArbiter(proto);
        var order = new List<int>();
        var gate = new object();

        Task<MoveResult> RunProbeAsync(int id) =>
            arbiter.RunSerializedProbeAsync(
                MotorPriority.Goal,
                async ct =>
                {
                    lock (gate)
                        order.Add(id * 10 + 1);
                    await proto.DelayAsync(TimeSpan.FromMilliseconds(80), ct);
                    lock (gate)
                        order.Add(id * 10 + 2);
                    return MoveResult.Arrived();
                },
                CancellationToken.None);

        var first = RunProbeAsync(1);
        var second = RunProbeAsync(2);
        await Task.WhenAll(first, second);

        Assert.Equal([11, 12, 21, 22], order);
    }

    [Fact]
    public void Distance_timeout_formula_matches_spec()
    {
        double shortMove = MotorGeometry.ComputeMoveTimeoutSeconds(28, MotorGeometry.DefaultMoveSpeed);
        Assert.InRange(shortMove, 4, 45);
        double longMove = MotorGeometry.ComputeMoveTimeoutSeconds(8000, MotorGeometry.DefaultMoveSpeed);
        Assert.Equal(45, longMove);
    }
}
using Fineage.QaBots.Motors;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class QaCombatMoveGuardTests
{
    [Fact]
    public async Task SendMove_refuses_while_attack_request_pending()
    {
        var time = new FakeTimeProvider();
        var proto = new SimulatedMotorProtocol(time) { SimulatePendingCombatApproach = true };
        SendMoveOutcome outcome = await proto.SendMoveAsync(100, 100, 0, CancellationToken.None);

        Assert.Equal(SendMoveOutcome.Refused, outcome);
    }
}
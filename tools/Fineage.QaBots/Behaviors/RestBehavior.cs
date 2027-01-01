using Fineage.QaBots.Motors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class RestBehavior : IQaBehavior
{
    public QaBehaviorActivityExpectation ActivityExpectation => QaBehaviorActivityExpectation.Passive;

    public string Name => "rest";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        if (ctx.Channel is not QaActionChannel channel)
            return new QaActionResult.ConfigurationError("motor_arbiter", "rest requires QaActionChannel");

        var thresholds = new RestThresholds(
            Brain.QaAutonomousBrainConfig.DefaultRestStartHpFraction,
            Brain.QaAutonomousBrainConfig.DefaultRestStopHpFraction);
        var outcome = await channel.Motors.RunRestAsync(thresholds, ct);
        return outcome switch
        {
            RestMotorOutcome.Recovered => new QaActionResult.Ok("rest recovered"),
            RestMotorOutcome.InterruptedByAttack => new QaActionResult.Ok("rest interrupted by attack"),
            RestMotorOutcome.Dead => new QaActionResult.Refused("dead", "rest while dead"),
            _ => new QaActionResult.Timeout("rest did not reach recovery threshold"),
        };
    }
}
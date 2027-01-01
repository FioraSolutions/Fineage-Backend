using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>
/// Load-test account teleport mid-scenario (zone <c>FINEAGE_ZONE_LOADTEST_TELEPORT=1</c>).
/// Uses the first step <see cref="QaScenarioStep.Waypoints"/> entry or scenario spawn.
/// </summary>
public sealed class QaLoadtestRelocateBehavior : IQaBehavior
{
    public string Name => "qa_loadtest_relocate";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        if (!ctx.Scenario.RequireLoadtestSpawnRelocate)
            return new QaActionResult.Refused(
                "loadtest_relocate_disabled",
                "panel and retail scenarios must walk; loadtest teleport is not enabled");

        var wp = ctx.CurrentStep?.Waypoints is { Count: > 0 } wps
            ? wps[0]
            : new QaWaypoint
            {
                X = ctx.Scenario.SpawnX,
                Y = ctx.Scenario.SpawnY,
                Z = ctx.Scenario.SpawnZ
            };

        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException("qa_loadtest_relocate requires QaActionChannel");

        var result = await channel.LoadtestRelocateAsync(wp.X, wp.Y, wp.Z, ctx.CommandBudget, ct);
        if (result is QaActionResult.Ok)
            ctx.ProgressCounter++;
        return result;
    }
}
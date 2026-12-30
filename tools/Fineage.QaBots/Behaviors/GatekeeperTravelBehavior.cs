using Fineage.LoadTest.Travel;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>Gatekeeper travel with destination from Fineage datapack; fee checked against aCis when coords align.</summary>
public sealed class GatekeeperTravelBehavior : IQaBehavior
{
    public string Name => "gatekeeper_travel";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        var step = ctx.CurrentStep ?? throw new InvalidOperationException("gatekeeper_travel requires step fields");
        int gkNpc = step.GatekeeperNpcTemplateId
            ?? throw new InvalidOperationException("gatekeeper_travel requires gatekeeperNpcTemplateId");
        string list = step.TeleportList ?? "NORMAL";
        int destId = step.TeleportDestinationId
            ?? throw new InvalidOperationException("gatekeeper_travel requires teleportDestinationId");

        string dataDir = GatekeeperDirectory.ResolveDataDir(null);
        var directory = GatekeeperDirectory.Load(dataDir);
        if (!directory.TryDestination(gkNpc, list, destId, out TeleportDestination dest))
        {
            return new QaActionResult.Refused(
                "unknown_teleport",
                $"gatekeeper {gkNpc} list {list} id {destId} not in teleports.json");
        }

        int fineageFee = GatekeeperRoutes.ReadFineageAdenaFee(directory, dest);
        var acis = new AcisTeleportXmlIndex(AcisClassSkillOracle.FindRepoRoot());
        var feeMismatches = GatekeeperRoutes.CompareDestination(dest, fineageFee, acis);
        if (feeMismatches.Any(m => m.Field == "adena_fee"))
        {
            var m = feeMismatches.First(m => m.Field == "adena_fee");
            return new QaActionResult.Refused(
                "acis_teleport_fee_mismatch",
                $"{dest.Name}: fineage fee {m.FineageValue} vs aCis {m.AcisValue}");
        }

        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException("gatekeeper_travel requires QaActionChannel");
        var travel = await channel.GatekeeperTravelAsync(gkNpc, list, destId, dest, ctx.CommandBudget, ct);
        if (travel is QaActionResult.Ok)
            ctx.ProgressCounter++;
        return travel;
    }
}
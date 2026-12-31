using Fineage.LoadTest.Travel;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>Gatekeeper travel with aCis fee oracle and mandatory adena delta check after teleport.</summary>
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
        var mismatches = GatekeeperRoutes.CompareDestination(dest, fineageFee, acis);
        if (mismatches.Any(m => m.Field == "acis_match"))
        {
            var m = mismatches.First(m => m.Field == "acis_match");
            return new QaActionResult.Refused(
                "acis_teleport_coords_unverified",
                $"{dest.Name}: cannot verify fee — aCis row missing for coords {m.FineageValue}");
        }

        if (mismatches.Any(m => m.Field == "adena_fee"))
        {
            var m = mismatches.First(m => m.Field == "adena_fee");
            return new QaActionResult.Refused(
                "acis_teleport_fee_mismatch",
                $"{dest.Name}: fineage fee {m.FineageValue} vs aCis {m.AcisValue}");
        }

        if (fineageFee < 0)
        {
            return new QaActionResult.Refused(
                "teleport_fee_unknown",
                $"{dest.Name}: non-adena fee item — adena delta check not implemented");
        }

        long adenaBefore = ctx.Bot.Bag.Adena;
        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException("gatekeeper_travel requires QaActionChannel");
        var travel = await channel.GatekeeperTravelAsync(
            gkNpc,
            list,
            destId,
            dest,
            fineageFee,
            ctx.CommandBudget,
            ct);
        if (travel is not QaActionResult.Ok)
            return travel;

        long adenaAfter = ctx.Bot.Bag.Adena;
        long spent = adenaBefore - adenaAfter;
        if (spent != fineageFee)
        {
            return new QaActionResult.Refused(
                "teleport_fee_not_deducted",
                $"expected adena fee {fineageFee}, observed spend {spent} (before {adenaBefore}, after {adenaAfter})");
        }

        ctx.ProgressCounter++;
        return new QaActionResult.Ok($"gatekeeper travel ok fee {fineageFee} adena to {dest.Name}");
    }
}
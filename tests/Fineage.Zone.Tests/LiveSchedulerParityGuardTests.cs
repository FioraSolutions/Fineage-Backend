using System.Text.RegularExpressions;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// <c>ZoneWorld.RunCombatTickAsync</c> is a test-only aggregate. Anything it ticks must also be a stage of the live
/// scheduler (<c>InitSimulation</c>), otherwise a rule passes its tests and never runs on the server
/// (#1198: <c>TickSitTransitions</c> lived only in the aggregate, so a stand never cleared logical sitting).
/// </summary>
public sealed class LiveSchedulerParityGuardTests
{
    static string Zone()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Fineage.Backend.slnx")))
            dir = Path.GetDirectoryName(dir);
        Assert.True(dir != null, "Fineage.Backend.slnx not found above " + AppContext.BaseDirectory);
        return Path.Combine(dir!, "src", "Fineage.Zone", "World");
    }

    [Fact]
    public void Every_Tick_call_of_the_test_only_combat_aggregate_is_registered_on_the_live_scheduler()
    {
        string aggregate = File.ReadAllText(Path.Combine(Zone(), "ZoneWorldMobAi.cs"));
        int start = aggregate.IndexOf("Task RunCombatTickAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "RunCombatTickAsync not found in ZoneWorldMobAi.cs");
        string body = aggregate[start..aggregate.IndexOf("void CollectPendingHits", start, StringComparison.Ordinal)];
        // The movement stages run the per-region variants (TickPlayerMovementInRegion / TickNpcMovementInRegion).
        string live = File.ReadAllText(Path.Combine(Zone(), "ZoneWorldSimulation.cs")) +
                      File.ReadAllText(Path.Combine(Zone(), "ZoneWorldMovementStages.cs"));

        var missing = Regex.Matches(body, @"\b(Tick[A-Za-z]+)\(now\)")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .Where(name => !live.Contains(name + "(", StringComparison.Ordinal) &&
                           !live.Contains(name + "InRegion(", StringComparison.Ordinal))
            .ToList();

        Assert.True(missing.Count == 0,
            "RunCombatTickAsync ticks " + string.Join(", ", missing) +
            " but InitSimulation (the live scheduler) never registers it; add a stage in ZoneWorldSimulation.cs.");
    }
}

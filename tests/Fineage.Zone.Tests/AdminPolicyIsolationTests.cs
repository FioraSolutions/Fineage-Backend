using Fineage.Zone;
using Fineage.Zone.Security;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1242 part 2: the admin allowlist used to be one process-static mutable (ZoneAdmin.SetPolicyForTest),
/// so configuring one world/test silently reconfigured every other. The gate is now a per-world
/// <see cref="ZoneAdminPolicy"/> fixed at construction. On the old code this test cannot be expressed:
/// there was no per-world policy to pass (ZoneWorld took none) and the second world's grant could only
/// overwrite the first's through the same static — so the assertions below fail/left no seam to write them
/// against. Here both worlds live side by side with opposite policies.
/// </summary>
[Collection("Zone admin gate")]
public sealed class AdminPolicyIsolationTests
{
    static ZoneAdminPolicy GateWith(string name) => ZoneTestAdminPolicy.FromGrants([name]);

    [Fact]
    public void Two_gates_with_different_policies_do_not_leak_into_each_other()
    {
        var aliceGate = GateWith("Alice");
        var bobGate = GateWith("Bob");

        Assert.True(aliceGate.IsAdminAccount("Alice"));
        Assert.False(aliceGate.IsAdminAccount("Bob"));
        Assert.True(bobGate.IsAdminAccount("Bob"));
        Assert.False(bobGate.IsAdminAccount("Alice"));

        // An env-off gate and a wildcard gate built afterwards change nothing above.
        var envOff = ZoneTestAdminPolicy.FromGrants(["Alice"], enabled: false);
        Assert.Throws<InvalidOperationException>(() => ZoneTestAdminPolicy.FromGrants([ZoneAdminPolicy.AnyAccount]));

        Assert.False(envOff.IsAdminAccount("Alice"));
        Assert.True(aliceGate.IsAdminAccount("Alice"));
        Assert.False(aliceGate.IsAdminAccount("Mallory"));
        Assert.False(bobGate.IsAdminAccount("Mallory"));
    }

    [Fact]
    public async Task Two_worlds_keep_their_own_admin_gate_at_the_bypass_boundary()
    {
        var aliceWorld = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: GateWith("Alice"));
        var bobWorld = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: GateWith("Bob"));
        try
        {
            BenchPlayer alice = await aliceWorld.EnterAsync(account: "Alice", name: "Alice");
            BenchPlayer bobInAliceWorld = await aliceWorld.EnterAsync(account: "Bob", name: "Bob");
            BenchPlayer bob = await bobWorld.EnterAsync(account: "Bob", name: "Bob");
            BenchPlayer aliceInBobWorld = await bobWorld.EnterAsync(account: "Alice", name: "Alice");

            // Each world's own admin passes its gate; the other name is a stranger there.
            Assert.Null(await alice.BypassAsync(0, "admin_online"));
            Assert.Equal("forbidden", await bobInAliceWorld.BypassAsync(0, "admin_online"));

            Assert.Null(await bob.BypassAsync(0, "admin_online"));
            Assert.Equal("forbidden", await aliceInBobWorld.BypassAsync(0, "admin_online"));
        }
        finally
        {
            aliceWorld.Dispose();
            bobWorld.Dispose();
        }
    }

    [Fact]
    public void A_world_without_an_explicit_gate_loads_the_production_path_and_carries_it()
    {
        // Same default the zone host takes when Program.cs does not pass a gate: load from
        // env + data/admin-characters.json. Whatever that file grants in this checkout, the world
        // must expose that instance (no process static to diverge from).
        string? prior = Environment.GetEnvironmentVariable(Fineage.Game.FineageEnvironment.Variable);
        Environment.SetEnvironmentVariable(Fineage.Game.FineageEnvironment.Variable, "development");
        try
        {
            using var world = TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
            Assert.NotNull(world.AdminPolicy);
            Assert.Equal(world.AdminPolicy.Enabled, world.AdminEnabled);
            Assert.False(string.IsNullOrWhiteSpace(world.AdminPolicy.DescribePolicy()));
            Assert.False(string.IsNullOrWhiteSpace(world.AdminPolicy.LoadedFrom));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Fineage.Game.FineageEnvironment.Variable, prior);
        }
    }
}

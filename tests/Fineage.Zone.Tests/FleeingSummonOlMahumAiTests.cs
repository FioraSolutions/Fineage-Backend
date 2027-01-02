using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>FleeingNPCs</c>, <c>OlMahumGeneral</c>, <c>SummonMinions</c> (#1734 PR2).</summary>
public sealed class FleeingSummonOlMahumAiTests
{
    const int Px = NetTestKit.ElfX;
    const int Py = NetTestKit.ElfY;
    const int Pz = NetTestKit.ElfZ;

    static SpawnCatalog Map(string mapId, params SpawnNpcDefinition[] npcs) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [mapId] = new(mapId, true, npcs) });

    static SpawnNpcDefinition Mob(int objectId, int npcId) =>
        new(objectId, npcId, "Mob", Px + 40, Py, Pz, 0, true, 10_000, 100f, 50f, 0, 0);

    static async Task<(NetTestKit Kit, ZoneEntity Player, ZoneEntity Mob)> EnterAsync(string mapId, int objectId, int npcId)
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(mapId, Mob(objectId, npcId)), mapId);
        Assert.True(kit.World.TryGetEntityById(objectId, out var mob));
        var (_, player) = await kit.EnterAsync();
        return (kit, player, mob!);
    }

    [Fact]
    public async Task Fleeing_elpy_does_not_counter_attack_when_hit()
    {
        const int id = 9_301_001;
        var (kit, player, elpy) = await EnterAsync("flee1734", id, 20432);
        kit.World.ApplyNpcDamageOnStep(player, elpy, 1);
        Assert.Equal(0, elpy.AggroTargetId);
        Assert.Empty(elpy.HateList);
    }

    [Fact]
    public async Task OlMahum_general_shouts_on_first_attack()
    {
        const int id = 9_301_010;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map("olm1734", Mob(id, 20438)), "olm1734");
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(id, out var general));
        var (_, player) = await kit.EnterAsync();
        kit.World.ApplyNpcDamageOnStep(player, general!, 1);
        var say = Assert.Single(rec.Says());
        Assert.Contains("humiliation", say.Text, StringComparison.OrdinalIgnoreCase);
        Assert.True(general!.AttackableAiScriptLatched);
    }

    /// <summary>aCis Splendor uses <c>roll &gt; 5</c>; keep SummonMinions test off Splendor replace path.</summary>
    sealed class NoSplendorCombatRandom : Random
    {
        public override int Next(int maxValue) => maxValue <= 1 ? 0 : maxValue - 1;
        public override int Next(int minValue, int maxValue) => maxValue - 1;
    }

    [Fact]
    public async Task SummonMinions_leader_spawns_minions_once_and_minion_hates_attacker()
    {
        const int id = 9_301_020;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map("sum1734", Mob(id, 21524)), "sum1734",
            combatRandom: new NoSplendorCombatRandom());
        Assert.True(kit.World.TryGetEntityById(id, out var leader));
        var (_, player) = await kit.EnterAsync();
        leader = kit.World.TryGetEntityById(id, out var live) ? live : leader;
        kit.World.ApplyNpcDamageOnStep(player, leader, 1);
        Assert.Equal(1, kit.World.CountNpcByTemplate(21525));
        var minion = kit.World.FindNpcByTemplate(21525);
        Assert.NotNull(minion);
        Assert.Equal(player.ObjectId, minion!.AggroTargetId);
        int before = kit.World.CountNpcByTemplate(21525);
        kit.World.ApplyNpcDamageOnStep(player, leader, 1);
        Assert.Equal(before, kit.World.CountNpcByTemplate(21525));
    }
}
using Fineage.Zone.Spawns;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>PolymorphingOnAttack</c>, <c>PolymorphingAngel</c>, <c>Splendor</c> (#1734 PR3).</summary>
public sealed class PolymorphSplendorAiTests
{
    const int Px = NetTestKit.ElfX;
    const int Py = NetTestKit.ElfY;
    const int Pz = NetTestKit.ElfZ;

    static SpawnCatalog Map(string mapId, params SpawnNpcDefinition[] npcs) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [mapId] = new(mapId, true, npcs) });

    static SpawnNpcDefinition Mob(int objectId, int npcId) =>
        new(objectId, npcId, "Mob", Px + 40, Py, Pz, 0, true, 10_000, 100f, 50f, 0, 0);

    [Fact]
    public async Task PolymorphingOnAttack_replaces_mob_with_chat_and_attacker_hate()
    {
        const int id = 9_301_100;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map("poly1734", Mob(id, 21261)), "poly1734",
            combatRandom: new AlwaysLandCombatRandom());
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(id, out var larva));
        var (_, player) = await kit.EnterAsync();
        kit.World.ApplyNpcDamageOnStep(player, larva!, 1);
        Assert.False(kit.World.TryGetEntityById(id, out _));
        Assert.Equal(1, kit.World.CountNpcByTemplate(21262));
        var next = kit.World.FindNpcByTemplate(21262);
        Assert.NotNull(next);
        Assert.Equal(player.ObjectId, next!.AggroTargetId);
        var say = Assert.Single(rec.Says());
        Assert.Contains("fool", say.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PolymorphingAngel_spawns_angel_on_death_with_attacker_hate()
    {
        const int id = 9_301_110;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map("angel1734", Mob(id, 20830)), "angel1734");
        Assert.True(kit.World.TryGetEntityById(id, out var guard));
        var (_, player) = await kit.EnterAsync();
        kit.World.ApplyNpcDamageOnStep(player, guard!, guard!.MaxHp);
        Assert.Equal(1, kit.World.CountNpcByTemplate(20859));
        var angel = kit.World.FindNpcByTemplate(20859);
        Assert.NotNull(angel);
        Assert.Equal(player.ObjectId, angel!.AggroTargetId);
    }

    [Fact]
    public async Task Splendor_replace_transforms_on_attack_without_kill_loot()
    {
        const int id = 9_301_120;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map("spl1734", Mob(id, 21521)), "spl1734",
            combatRandom: new AlwaysLandCombatRandom());
        Assert.True(kit.World.TryGetEntityById(id, out var claws));
        var (_, player) = await kit.EnterAsync();
        int dropsBefore = kit.World.GroundItemCount();
        kit.World.ApplyNpcDamageOnStep(player, claws!, 50);
        Assert.False(kit.World.TryGetEntityById(id, out _));
        Assert.Equal(1, kit.World.CountNpcByTemplate(21522));
        Assert.Equal(dropsBefore, kit.World.GroundItemCount());
        var transformed = kit.World.FindNpcByTemplate(21522);
        Assert.NotNull(transformed);
        Assert.Equal(player.ObjectId, transformed!.AggroTargetId);
    }

    [Fact]
    public async Task Splendor_clone_spawns_once_per_life_until_kill()
    {
        const int id = 9_301_130;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map("splc1734", Mob(id, 21539)), "splc1734",
            combatRandom: new AlwaysLandCombatRandom());
        Assert.True(kit.World.TryGetEntityById(id, out var wailing));
        var (_, player) = await kit.EnterAsync();
        kit.World.ApplyNpcDamageOnStep(player, wailing!, 1);
        Assert.True(kit.World.TryGetEntityById(id, out _));
        // aCis also runs SummonMinions on 21539; Splendor clone adds at most one extra 21540 per life.
        int afterFirst = kit.World.CountNpcByTemplate(21540);
        Assert.True(afterFirst >= 1);
        kit.World.ApplyNpcDamageOnStep(player, wailing!, 1);
        Assert.Equal(afterFirst, kit.World.CountNpcByTemplate(21540));
    }
}
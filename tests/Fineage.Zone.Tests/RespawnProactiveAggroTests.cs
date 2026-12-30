using Fineage.Zone.Interest;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

using ZoneSimulationSettings = Fineage.Zone.ZoneSimulationSettings;

namespace Fineage.Zone.Tests;

/// <summary>
/// Fixed-spawn respawn must re-enroll mob AI (<c>TrackThink</c>) so proactive aggro works after decay (#1537).
/// Uses real corpse decay and spawn respawn timers — never calls <c>FanoutNewNpc</c> from tests.
/// </summary>
public sealed class RespawnProactiveAggroTests
{
    const int AggressiveMobId = 9_620_001;
    const int PassiveMobId = 9_620_002;
    const int RespawnDelaySec = 12;
    const int CorpseAdvanceMinutes = 10;

    static SpawnNpcDefinition AggressiveMob(int objectId, int dx = 80) =>
        new(objectId, 20_472, "Kaboo Captain", NetTestKit.ElfX + dx, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
            true, 500, 80f, 40f, RespawnDelaySec, 0, "", "Monster",
            Level: 5, AttackRange: 40, AttackSpeed: 253, Aggressive: true, AggroRange: 400,
            ClanHelpRange: 0, Clans: [], Lethalable: true);

    static SpawnNpcDefinition PassiveMob() =>
        new(PassiveMobId, 20_001, "Gremlin", NetTestKit.ElfX + 80, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
            true, 80, 80f, 40f, RespawnDelaySec, 0, "", "Monster",
            Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 400,
            ClanHelpRange: 0, Clans: [], Lethalable: true);

    static SpawnCatalog Map(params SpawnNpcDefinition[] npcs) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["respawn-aggro"] = new("respawn-aggro", true, npcs)
        });

    static NetTestKit Kit(params SpawnNpcDefinition[] npcs) =>
        new(LoadTestCombatSettings.Disabled, Map(npcs), "respawn-aggro", aoi: new GridAoi(512),
            combatRandom: new Random(1537));

    static bool Thinking(ZoneWorld world, int objectId)
    {
        Assert.True(world.TryGetEntityById(objectId, out var npc));
        return (npc.ActiveSets & ActiveSets.Thinking) != 0;
    }

    static int ThinkingNpcCount(ZoneWorld world) => world.ActiveSetCounts.Thinking;

    static async Task KillThroughRespawnAsync(NetTestKit kit, int objectId, ZoneEntity player, ZoneEntity mob)
    {
        kit.World.ApplyNpcDamageOnStep(player, mob, 99_999);
        Assert.True(mob.Dead);
        kit.Now = kit.Now.AddMinutes(CorpseAdvanceMinutes);
        kit.World.AdvanceSpawnSystem();
        Assert.False(kit.World.TryGetEntityById(objectId, out _));
        kit.Now = kit.Now.AddSeconds(RespawnDelaySec + 2);
        kit.World.AdvanceSpawnSystem();
        Assert.True(kit.World.TryGetEntityById(objectId, out var respawned));
        Assert.False(respawned.Dead);
    }

    static async Task RunCombatSecondsAsync(NetTestKit kit, int seconds)
    {
        int step = ZoneSimulationSettings.StepMilliseconds;
        int ticks = Math.Max(1, seconds * 1000 / step);
        for (int i = 0; i < ticks; i++)
        {
            kit.Now = kit.Now.AddMilliseconds(step);
            kit.World.StepSimulation();
            await kit.World.RunCombatTickAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Respawn_with_player_in_range_thinks_respects_global_aggro_ramp_then_aggroes()
    {
        var kit = Kit(AggressiveMob(AggressiveMobId));
        var (_, player) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(AggressiveMobId, out var mob));
        await KillThroughRespawnAsync(kit, AggressiveMobId, player, mob);
        Assert.True(kit.World.TryGetEntityById(AggressiveMobId, out var respawned));

        Assert.True(Thinking(kit.World, AggressiveMobId));
        Assert.True(respawned.GlobalAggro < 0);
        await RunCombatSecondsAsync(kit, 2);
        Assert.Equal(0, respawned.AggroTargetId);

        await RunCombatSecondsAsync(kit, 12);
        Assert.True(respawned.GlobalAggro >= 0);
        respawned.NextAggroScanMs = 0;
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(player.ObjectId, respawned.AggroTargetId);
    }

    [Fact]
    public async Task Respawn_with_no_watcher_then_player_arrives_aggroes_after_ramp()
    {
        var kit = Kit(AggressiveMob(AggressiveMobId));
        var (session, player) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(AggressiveMobId, out var mob));
        kit.World.ApplyNpcDamageOnStep(player, mob, 99_999);
        Assert.True(mob.Dead);

        kit.World.TeleportPlayer(session, NetTestKit.ElfX + 8_000, NetTestKit.ElfY + 8_000, NetTestKit.ElfZ);
        await RunCombatSecondsAsync(kit, 3);
        kit.Now = kit.Now.AddMinutes(CorpseAdvanceMinutes);
        kit.World.AdvanceSpawnSystem();
        Assert.False(kit.World.TryGetEntityById(AggressiveMobId, out _));
        kit.Now = kit.Now.AddSeconds(RespawnDelaySec + 2);
        kit.World.AdvanceSpawnSystem();
        Assert.True(kit.World.TryGetEntityById(AggressiveMobId, out var respawned));
        Assert.DoesNotContain(AggressiveMobId, player.Knownlist);
        Assert.False(Thinking(kit.World, AggressiveMobId));

        kit.World.TeleportPlayer(session, NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ);
        await RunCombatSecondsAsync(kit, 2);
        Assert.Contains(AggressiveMobId, player.Knownlist);
        Assert.True(Thinking(kit.World, AggressiveMobId));

        await RunCombatSecondsAsync(kit, 12);
        respawned.NextAggroScanMs = 0;
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(player.ObjectId, respawned.AggroTargetId);
    }

    [Fact]
    public async Task Passive_mob_respawns_into_think_without_attacking()
    {
        var kit = Kit(PassiveMob());
        var (_, player) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(PassiveMobId, out var mob));
        await KillThroughRespawnAsync(kit, PassiveMobId, player, mob);
        Assert.True(kit.World.TryGetEntityById(PassiveMobId, out var respawned));
        Assert.True(Thinking(kit.World, PassiveMobId));

        respawned.GlobalAggro = 0;
        respawned.NextAggroScanMs = 0;
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, respawned.AggroTargetId);
        Assert.False(respawned.Aggressive);
    }

    [Fact]
    public async Task Two_kill_respawn_cycles_aggro_each_time_with_single_thinking_slot()
    {
        var kit = Kit(AggressiveMob(AggressiveMobId));
        var (_, player) = await kit.EnterAsync();

        for (int cycle = 0; cycle < 2; cycle++)
        {
            Assert.True(kit.World.TryGetEntityById(AggressiveMobId, out var mob));
            int thinkingBefore = ThinkingNpcCount(kit.World);
            await KillThroughRespawnAsync(kit, AggressiveMobId, player, mob);
            Assert.True(kit.World.TryGetEntityById(AggressiveMobId, out var respawned));
            Assert.True(Thinking(kit.World, AggressiveMobId));
            Assert.Equal(thinkingBefore, ThinkingNpcCount(kit.World));

            await RunCombatSecondsAsync(kit, 12);
            respawned.NextAggroScanMs = 0;
            await kit.World.RunCombatTickAsync(CancellationToken.None);
            await kit.World.RunCombatTickAsync(CancellationToken.None);
            Assert.Equal(player.ObjectId, respawned.AggroTargetId);
        }
    }
}
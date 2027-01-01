using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1039 PR 1 — aCis 382 mob AI walk/faction parity (Tier 3).</summary>
public sealed class Fin1039MobAiWalkParityPr1Tests
{
    const int Gremlin = 20001;
    const int VictimId = 9_103_901;
    const int AllyId = 9_103_902;
    const int ImmobileId = 9_103_903;
    const int RaidId = 9_103_904;

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["fin1039"] = new("fin1039", true,
            [
                new SpawnNpcDefinition(VictimId, Gremlin, "Victim",
                    NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 50_000, 120f, 60f, 60, 0, "", "Monster",
                    Level: 20, Aggressive: false, AggroRange: 0,
                    ClanHelpRange: 400, Clans: ["orc_clan"], Lethalable: true),
                new SpawnNpcDefinition(AllyId, Gremlin, "Ally",
                    NetTestKit.ElfX + 50, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 50_000, 120f, 60f, 60, 0, "", "Monster",
                    Level: 20, Aggressive: false, AggroRange: 0,
                    ClanHelpRange: 400, Clans: ["orc_clan"], Lethalable: true),
                new SpawnNpcDefinition(ImmobileId, Gremlin, "Statue",
                    NetTestKit.ElfX + 200, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, Lethalable: true),
                new SpawnNpcDefinition(RaidId, Gremlin, "RaidLord",
                    NetTestKit.ElfX + 400, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 500_000, 120f, 60f, 60, 0, "", "RaidBoss",
                    Level: 40, Aggressive: false, AggroRange: 0, Lethalable: true),
            ])
        });

    [Fact]
    public async Task Attack_timeout_disengages_with_walk_not_teleport()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "fin1039",
            combatRandom: new Random(10_391));
        var (_, player) = await kit.EnterAsync(x: NetTestKit.ElfX + 120);
        Assert.True(kit.World.TryGetEntityById(VictimId, out var mob));
        int pulledX = mob.HomeX + 600;
        mob.X = pulledX;
        kit.World.ApplyNpcDamageOnStep(player, mob, 80);
        Assert.True(mob.AggroTargetId > 0);
        mob.AttackTimeoutAtMs = 1;

        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.Equal(0, mob.AggroTargetId);
        Assert.Equal(pulledX, mob.X);
        Assert.True(mob.ReturningHome || mob.MoveActive || mob.HomeX == pulledX);
    }

    [Fact]
    public void Aggro_forget_range_is_2000_on_planar_boundary()
    {
        const int ax = 1000;
        const int ay = 2000;
        Assert.True(ZoneCombat.WithinAggroForgetRange(ax, ay, ax + 2000, ay));
        Assert.False(ZoneCombat.WithinAggroForgetRange(ax, ay, ax + 2001, ay));
    }

    [Fact]
    public async Task Damage_path_faction_assist_adds_hate_on_idle_ally_with_los()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "fin1039",
            regionExecutor: SequentialRegionExecutor.Instance);
        var (_, player) = await kit.EnterAsync(x: NetTestKit.ElfX + 120);
        Assert.True(kit.World.TryGetEntityById(VictimId, out var victim));
        Assert.True(kit.World.TryGetEntityById(AllyId, out var ally));
        Assert.Equal(0, ally.AggroTargetId);

        kit.World.ApplyNpcDamageOnStep(player, victim, 40);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.Equal(1L, ally.HateList.GetValueOrDefault(player.ObjectId));
    }

    [Fact]
    public async Task Faction_assist_skips_ally_already_in_combat()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "fin1039",
            regionExecutor: SequentialRegionExecutor.Instance);
        var (_, player) = await kit.EnterAsync(x: NetTestKit.ElfX + 120);
        var (_, decoy) = await kit.EnterAsync(x: NetTestKit.ElfX + 200);
        Assert.True(kit.World.TryGetEntityById(VictimId, out var victim));
        Assert.True(kit.World.TryGetEntityById(AllyId, out var ally));
        ally.AggroTargetId = decoy.ObjectId;
        ally.HateList[decoy.ObjectId] = 99;

        kit.World.ApplyNpcDamageOnStep(player, victim, 40);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.False(ally.HateList.ContainsKey(player.ObjectId));
        Assert.Equal(decoy.ObjectId, ally.AggroTargetId);
    }

    [Fact]
    public async Task Can_move_false_mob_does_not_chase()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "fin1039");
        var (_, player) = await kit.EnterAsync(x: NetTestKit.ElfX + 250);
        Assert.True(kit.World.TryGetEntityById(ImmobileId, out var mob));
        mob.CanMove = false;
        int startX = mob.X;
        kit.World.ApplyNpcDamageOnStep(player, mob, 30);
        Assert.Equal(player.ObjectId, mob.AggroTargetId);

        for (int i = 0; i < 8; i++)
        {
            kit.Now = kit.Now.AddMilliseconds(ZoneSimulationSettings.StepMilliseconds);
            await kit.World.RunCombatTickAsync(CancellationToken.None);
        }

        Assert.Equal(startX, mob.X);
        Assert.False(mob.MoveActive);
    }

    [Fact]
    public async Task Raid_boss_never_random_walks()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "fin1039",
            combatRandom: new AlwaysRandomWalkRoll());
        var (_, _) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(RaidId, out var raid));
        Assert.True(raid.IsNoRndWalk);
        int x0 = raid.X;
        int y0 = raid.Y;

        for (int i = 0; i < 12; i++)
        {
            kit.Now = kit.Now.AddMilliseconds(ZoneSimulationSettings.StepMilliseconds);
            kit.World.StepSimulationWithoutEconomyWait();
        }

        Assert.Equal(x0, raid.X);
        Assert.Equal(y0, raid.Y);
        Assert.False(raid.MoveActive);
    }

    sealed class AlwaysRandomWalkRoll : Random
    {
        public override int Next(int maxValue) => maxValue == 30 ? 0 : 0;
    }
}
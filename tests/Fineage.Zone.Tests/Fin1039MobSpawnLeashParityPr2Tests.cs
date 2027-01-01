using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1039 PR 2 — aCis respawn jitter, territory spawn placement, and return-home/leash against territory.</summary>
public sealed class Fin1039MobSpawnLeashParityPr2Tests
{
    const int MobId = 9_103_920;
    const int Gremlin = 20001;
    static readonly (int X, int Y)[] CedricRing =
    [
        (-71944, 258332),
        (-71316, 257772),
        (-70728, 258468),
        (-71364, 259000),
    ];

    static SpawnTerritoryDefinition CedricTerritory() =>
        new(CedricRing, MinZ: -3200, MaxZ: -3100);

    static SpawnCatalog TerritoryMap(SpawnTerritoryDefinition territory) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["fin1039-pr2"] = new("fin1039-pr2", true,
            [
                new SpawnNpcDefinition(MobId, Gremlin, "TerritoryGremlin",
                    CedricRing[0].X, CedricRing[0].Y, -3148, 0,
                    true, 500, 120f, 60f, 60, 15, "", "Monster",
                    Level: 5, Aggressive: false, AggroRange: 0, Lethalable: true,
                    SpawnTerritory: territory),
            ]),
        });

    [Fact]
    public void Territory_materialize_places_mob_inside_polygon()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, TerritoryMap(CedricTerritory()),
            "fin1039-pr2", spawnRandom: new Random(10_392));
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        Assert.True(SpawnTerritoryPlacement.Contains(CedricTerritory(), mob.X, mob.Y));
        Assert.Equal(mob.X, mob.HomeX);
        Assert.Equal(mob.Y, mob.HomeY);
    }

    [Fact]
    public async Task Outside_territory_triggers_walk_home_not_teleport()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, TerritoryMap(CedricTerritory()),
            "fin1039-pr2", combatRandom: new Random(10_393));
        await kit.EnterAsync(x: CedricRing[0].X + 30, y: CedricRing[0].Y, z: -3148);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int homeX = mob.HomeX;
        int homeY = mob.HomeY;
        mob.X = CedricRing[0].X - 500;
        mob.Y = CedricRing[0].Y;
        Assert.False(SpawnTerritoryPlacement.Contains(CedricTerritory(), mob.X, mob.Y));

        int pulledX = mob.X;
        kit.World.BumpNpcThink(mob);
        kit.World.RunNpcThinkTick(kit.Now.ToUnixTimeMilliseconds());
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        Assert.True(mob.ReturningHome || mob.MoveActive);
        Assert.Equal(pulledX, mob.X);
        Assert.NotEqual(homeX, mob.X);
    }

    [Fact]
    public void Symmetric_respawn_delay_uses_negative_jitter()
    {
        var catalog = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["jitter"] = new("jitter", true,
            [
                new SpawnNpcDefinition(MobId, Gremlin, "Jitter",
                    NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 80, 80f, 40f,
                    RespawnDelaySeconds: 40,
                    RespawnRandomSeconds: 15,
                    NpcType: "Monster",
                    Level: 1,
                    Lethalable: true),
            ]),
        });
        var clock = new SteppedClock(DateTimeOffset.UtcNow);
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, catalog, "jitter",
            spawnRandom: new OffsetSpawnRandom(-7),
            clock: () => clock.Now);
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        long beforeMs = clock.Now.ToUnixTimeMilliseconds();
        kit.World.DespawnNpcNow(mob.ObjectId);
        long? due = kit.World.SpawnRespawnDueUnixMs(mob.ObjectId);
        Assert.NotNull(due);
        long deltaMs = due.Value - beforeMs;
        var (min, max) = MobSpawnRespawn.DelayBounds(40, 15);
        Assert.InRange(deltaMs, min * 1000L, max * 1000L);
        Assert.InRange(deltaMs, 32_500, 33_500);
    }

    sealed class SteppedClock(DateTimeOffset start)
    {
        public DateTimeOffset Now { get; private set; } = start;
    }

    sealed class OffsetSpawnRandom(int offsetSeconds) : Random
    {
        public override int Next(int minValue, int maxValue) =>
            minValue <= offsetSeconds && offsetSeconds < maxValue
                ? offsetSeconds
                : base.Next(minValue, maxValue);
    }
}
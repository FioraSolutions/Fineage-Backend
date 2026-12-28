using Fineage.Accounts;
using Fineage.Testing;
using Fineage.Login;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

public sealed class ZoneSpawnRespawnTests
{
    [Fact]
    public async Task Gremlin_reappears_after_datapack_respawn_delay()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var gremlin = TalkingIsland.Gremlins[0];
        var row = new SpawnNpcDefinition(
            gremlin.ObjectId,
            gremlin.NpcId,
            gremlin.Name,
            gremlin.X,
            gremlin.Y,
            gremlin.Z,
            gremlin.Heading,
            gremlin.Attackable,
            TalkingIsland.GremlinMaxHp,
            gremlin.RunSpeed,
            gremlin.WalkSpeed,
            RespawnDelaySeconds: 2,
            RespawnRandomSeconds: 0,
            Title: gremlin.Title ?? "",
            NpcType: string.IsNullOrEmpty(gremlin.NpcType) ? "Monster" : gremlin.NpcType,
                      Lethalable: true);

        var catalog = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            [SpawnCatalog.DefaultMapId] = new(SpawnCatalog.DefaultMapId, Enabled: true, [row])
        });

        var clock = new SteppedClock(DateTimeOffset.UtcNow);
        var world = ZoneHandoffTestKit.OwnForZone(zoneId, new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            spawnCatalog: catalog,
            clock: () => clock.Now,
            spawnRandom: new Random(0)
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(store, new ZoneTicketStore(store, zoneId), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        var ticket = login.Play("spawn", "secretsecret1", "Hero", HumanClasses.Fighter).Value!;
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session, store, world.SessionOwner, ticket, DateTimeOffset.UtcNow, world);
        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));

        Assert.Null(await world.TryMoveAsync(session, gremlin.X, gremlin.Y, gremlin.Z, CancellationToken.None));
        Assert.Null(await world.TrySelectTargetAsync(session, gremlin.ObjectId,
            CancellationToken.None));

        // Damage is Mobius 76*pAtk*proximity/pDef; swing until the gremlin is dead (attack refused).
        for (int hit = 0; hit < TalkingIsland.GremlinMaxHp; hit++)
        {
            if (await world.TryAttackAsync(session, gremlin.ObjectId,
                    CancellationToken.None) != null)
                break;
            // Re-click on the target being hit keeps the running attack (no double swing);
            // the auto-attack tick swings every Pspd interval and damage lands at hitTime.
            clock.Advance(TimeSpan.FromMilliseconds(ZoneCombat.PlayerMeleeHitDelayMs));
            await world.RunCombatTickAsync(CancellationToken.None);
            clock.Advance(TimeSpan.FromMilliseconds(ZoneCombat.AutoAttackIntervalMs - ZoneCombat.PlayerMeleeHitDelayMs));
            await world.RunCombatTickAsync(CancellationToken.None);
        }

        Assert.True(
            world.TryGetEntityById(gremlin.ObjectId, out var dead) && dead.CurHp <= 0,
            "gremlin must be dead before corpse decay and respawn timing are asserted");

        // Still a corpse shortly after death (well before DEFAULT_CORPSE_TIME).
        clock.Advance(TimeSpan.FromSeconds(1));
        world.AdvanceSpawnSystem();
        Assert.Contains(gremlin.ObjectId, world.NpcObjectIds);

        // AdvanceSpawnSystem pins tick time to the step grid (SimulationClock.TickAt); pad one step past corpse time.
        clock.Advance(TimeSpan.FromMilliseconds(
            ZoneCombat.CorpseDecayMs + ZoneSimulationSettings.StepMilliseconds - 1000));
        world.AdvanceSpawnSystem();
        Assert.DoesNotContain(gremlin.ObjectId, world.NpcObjectIds);

        clock.Advance(TimeSpan.FromSeconds(2));
        world.AdvanceSpawnSystem();

        Assert.Contains(gremlin.ObjectId, world.NpcObjectIds);
    }

    sealed class SteppedClock(DateTimeOffset start)
    {
        public DateTimeOffset Now { get; private set; } = start;

        public void Advance(TimeSpan delta) => Now += delta;
    }
}

using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Net.Host;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Fineage.Zone.Simulation;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>L2GuardInstance</c> proactive karma aggro (#1615).</summary>
public sealed class GuardPkAggroAcisTests
{
    const int SummonKat = 1111;
    const int FakeDeath = 60;
    const int SilentMove = 221;

    static SpawnCatalog Map(string id, params SpawnNpcDefinition[] npcs) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [id] = new(id, true, npcs) });

    static SpawnNpcDefinition CatalogGuard(int objectId, int npcId, int x, int y, int z)
    {
        var template = NpcCatalog.LoadDefault().ById[npcId];
        return SpawnCatalog.FromTemplate(objectId, template, x, y, z, heading: 0);
    }

    static SpawnNpcDefinition Leon(int objectId, int x, int y, int z) =>
        new(objectId, 30040, "Leon", x, y, z, 0, false, 3290, 160f, 50f, 0, 0, "Guard", "Guard",
            Level: 80, Aggressive: false, AggroRange: 1000, Lethalable: true);

    static void PrimeGuardScan(ZoneWorld world, params int[] guardIds)
    {
        foreach (int id in guardIds)
        {
            if (!world.TryGetEntityById(id, out var guard))
                continue;
            guard.GlobalAggro = 0;
            guard.NextAggroScanMs = 0;
            guard.ProactiveAggroAtMs = 0;
        }
    }

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    sealed class MutableClock
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
    }

    static async Task AdvanceCombatTickAsync(ZoneWorld world, MutableClock clock)
    {
        clock.Now = clock.Now.AddMilliseconds(ZoneSimulationSettings.StepMilliseconds);
        await world.RunCombatTickAsync(CancellationToken.None);
    }

    static void InstallPeaceAround(ZoneWorld world, int px, int py, int pz, int halfSize = 500)
    {
        world.Peace = new PeaceZones([
            new PeaceZone
            {
                Name = "guard_pk_peace_test",
                MinZ = pz - halfSize,
                MaxZ = pz + halfSize,
                Nodes = [
                    (px - halfSize, py - halfSize),
                    (px + halfSize, py - halfSize),
                    (px + halfSize, py + halfSize),
                    (px - halfSize, py + halfSize),
                ],
                MinX = px - halfSize,
                MaxX = px + halfSize,
                MinY = py - halfSize,
                MaxY = py + halfSize,
            }
        ]);
    }

    sealed class Rig : IDisposable
    {
        readonly IDisposable _zonePin;
        readonly string _zoneId;
        readonly MemoryAccountStore _store = MemoryAccountStore.InMemory();
        readonly LoginService _login;
        readonly string _mapId;
        readonly string _account;
        readonly string _characterName;

        public Rig(string acct, string mapId)
        {
            _account = acct;
            _mapId = mapId;
            _zonePin = ZoneHandoffTestKit.PinZoneId(out _zoneId);
            _login = new LoginService(_store, new ZoneTicketStore(_store, _zoneId), WorldStatePunishments.Gate(_store),
                LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(_login.Register(acct, "passpass1234").Ok);
            var created = _login.CreateHuman(acct, "PkHero", HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            _characterName = created.Value!.Name;
        }

        public async Task<(ZoneWorld world, ZoneEntity player)> EnterAsync(
            SpawnCatalog catalog,
            Random? combatRandom = null,
            ZoneAdminPolicy? adminPolicy = null)
        {
            ZoneHandoffTestKit.ReassertZoneId(_zoneId);
            var world = ZoneHandoffTestKit.OwnForZone(_zoneId, new ZoneWorld(
                loadTestCombat: LoadTestCombatSettings.Disabled,
                expertisePenalty: true,
                trainerSpLearn: true,
                accounts: _store,
                spawnCatalog: catalog,
                activeMapId: _mapId,
                ledgerJournal: new MemoryLedgerJournal(),
                combatRandom: combatRandom,
                adminPolicy: adminPolicy ?? ZoneTestAdminPolicy.DefaultWorldGate));
            var play = _login.Play(_account, "passpass1234", _characterName, HumanClasses.Fighter);
            Assert.True(play.Ok && play.Value != null, play.Message);
            var session = new ZoneSession();
            ZoneHandoffTestKit.BindSessionFromHandoff(session, _store, world.SessionOwner, play.Value!, DateTimeOffset.UtcNow, world);
            Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
            Assert.True(world.TryGetLivePlayer(session, out var player));
            return (world, player);
        }

        public void Dispose() => _zonePin.Dispose();
    }

    [Fact]
    public void IsTownGuard_excludes_siege_and_border_guard_types()
    {
        static ZoneEntity Npc(string type) => new() { Kind = ZoneEntityKind.Npc, NpcType = type };
        Assert.True(ZoneWorld.IsTownGuard(Npc("Guard")));
        Assert.False(ZoneWorld.IsTownGuard(Npc("SiegeGuard")));
        Assert.False(ZoneWorld.IsTownGuard(Npc("BorderGuard")));
    }

    [Fact]
    public async Task Sentinel_30217_catalog_defaults_aggroes_karma_player()
    {
        using var rig = new Rig("sen", "sen");
        var (_, probe) = await rig.EnterAsync(Map("sen"));
        var guardDef = CatalogGuard(9_100_300, 30217, probe.X + 80, probe.Y, probe.Z);
        Assert.False(guardDef.Aggressive);
        Assert.False(guardDef.Attackable);
        var (world, player) = await rig.EnterAsync(Map("sen", guardDef));
        PrimeGuardScan(world, 9_100_300);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(9_100_300, out var guard));
        Assert.Equal(0, guard.AggroTargetId);
        player.Karma = 50;
        guard.NextAggroScanMs = 0;
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(player.ObjectId, guard.AggroTargetId);
    }

    [Fact]
    public async Task Guard_does_not_aggro_karma_zero_or_pvp_flag_only()
    {
        using var rig = new Rig("inn", "inn");
        var (_, probe) = await rig.EnterAsync(Map("inn"));
        var (world, player) = await rig.EnterAsync(Map("inn", Leon(9_100_400, probe.X + 70, probe.Y, probe.Z)));
        player.PvpFlagged = true;
        player.Karma = 0;
        PrimeGuardScan(world, 9_100_400);
        Assert.True(world.TryGetEntityById(9_100_400, out var guard));
        guard.NextAggroScanMs = 0;
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, guard.AggroTargetId);
    }

    [Fact]
    public async Task Guard_in_peace_town_damages_pk_player()
    {
        const int px = -84_309, py = 242_995, pz = -3_700;
        const int guardId = 9_100_500;
        var swordGuard = SpawnCatalog.FromTemplate(
            guardId,
            NpcCatalog.LoadDefault().ById[30042],
            px + 45,
            py,
            pz,
            heading: 0);
        var map = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["peacetown"] = new("peacetown", true, [swordGuard]),
        });
        var clock = new MutableClock();
        var bench = new WorldBench(
            LoadTestCombatSettings.Disabled,
            spawns: map,
            mapId: "peacetown",
            geo: GeoEngine.Empty,
            clock: () => clock.Now,
            combatRandom: new AlwaysRoll());
        var actor = await bench.EnterAsync(
            "peacetown", "PkHero", classId: HumanClasses.Fighter,
            x: px, y: py, z: pz);
        var world = bench.World;
        InstallPeaceAround(world, px, py, pz);
        var player = actor.Player;
        player.MaxHp = 800;
        player.CurHp = 800;
        player.Karma = 500;
        Assert.True(world.Peace.Contains(player.X, player.Y, player.Z));
        PrimeGuardScan(world, guardId);
        await AdvanceCombatTickAsync(world, clock);
        Assert.True(world.TryGetEntityById(guardId, out var guard));
        Assert.Equal(player.ObjectId, guard.AggroTargetId);
        world.TeleportPlayer(actor.Session, guard.X - 35, guard.Y, guard.Z);
        int hp0 = player.CurHp;
        for (int i = 0; i < 240 && player.CurHp >= hp0; i++)
            await AdvanceCombatTickAsync(world, clock);
        Assert.True(player.CurHp < hp0);
    }

    [Fact]
    public async Task Guard_aggroes_pk_players_servitor()
    {
        using var rig = new Rig("summon", "summon");
        var (_, probe) = await rig.EnterAsync(Map("summon"));
        var (world, player) = await rig.EnterAsync(Map("summon", Leon(9_100_510, probe.X + 40, probe.Y, probe.Z)));
        player.Karma = 200;
        player.KnownSkills[SummonKat] = 1;
        var kat = world.SpawnServitor(player, SummonKat, 1)!;
        kat.X = player.X + 50;
        kat.Y = player.Y;
        kat.Z = player.Z;
        PrimeGuardScan(world, 9_100_510);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(9_100_510, out var guard));
        Assert.True(guard.AggroTargetId == player.ObjectId || guard.AggroTargetId == kat.ObjectId);
    }

    [Fact]
    public async Task Guard_ignores_pk_in_silent_move()
    {
        using var rig = new Rig("silent", "silent");
        var (_, probe) = await rig.EnterAsync(Map("silent"));
        var (world, player) = await rig.EnterAsync(Map("silent", Leon(9_100_520, probe.X + 50, probe.Y, probe.Z)));
        player.Karma = 100;
        player.KnownSkills[SilentMove] = 1;
        Assert.True(player.Session is { });
        Assert.Null(await world.TrySkillUseAsync(player.Session, SilentMove, 0, CancellationToken.None));
        PrimeGuardScan(world, 9_100_520);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(9_100_520, out var guard));
        Assert.Equal(0, guard.AggroTargetId);
    }

    [Fact]
    public async Task Guard_ignores_invisible_staff_with_karma()
    {
        const string gmAcct = "staffpk1615";
        var policy = ZoneTestAdminPolicy.FromGrants([], new Dictionary<string, string> { [gmAcct] = "gm" });
        using var rig = new Rig(gmAcct, "staffpk");
        var (_, probe) = await rig.EnterAsync(Map("staffpk"), adminPolicy: policy);
        var (world, player) = await rig.EnterAsync(Map("staffpk", Leon(9_100_530, probe.X + 50, probe.Y, probe.Z)), adminPolicy: policy);
        player.Karma = 300;
        player.Invisible = true;
        PrimeGuardScan(world, 9_100_530);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(9_100_530, out var guard));
        Assert.Equal(0, guard.AggroTargetId);
    }

    [Fact]
    public async Task Guard_ignores_pk_during_recent_fake_death_protection()
    {
        string? prev = Environment.GetEnvironmentVariable(ZoneNpcSettings.PlayerFakeDeathUpProtectionMsVariable);
        Environment.SetEnvironmentVariable(ZoneNpcSettings.PlayerFakeDeathUpProtectionMsVariable, "5000");
        try
        {
            using var rig = new Rig("fakeDeath1615", "fakeDeath1615");
            var (_, probe) = await rig.EnterAsync(Map("fakeDeath1615"));
            var (world, player) = await rig.EnterAsync(Map("fakeDeath1615", Leon(9_100_540, probe.X + 50, probe.Y, probe.Z)));
            player.Karma = 120;
            player.RecentFakeDeathUntilMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 10_000;
            PrimeGuardScan(world, 9_100_540);
            await world.RunCombatTickAsync(CancellationToken.None);
            Assert.True(world.TryGetEntityById(9_100_540, out var guard));
            Assert.Equal(0, guard.AggroTargetId);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ZoneNpcSettings.PlayerFakeDeathUpProtectionMsVariable, prev);
        }
    }

    [Fact]
    public async Task Guard_drops_proactive_fight_when_karma_cleared()
    {
        using var rig = new Rig("kdrop", "kdrop");
        var (_, probe) = await rig.EnterAsync(Map("kdrop"));
        var (world, player) = await rig.EnterAsync(Map("kdrop", Leon(9_100_400, probe.X + 70, probe.Y, probe.Z)));
        PrimeGuardScan(world, 9_100_400);
        player.Karma = 80;
        Assert.True(world.TryGetEntityById(9_100_400, out var guard));
        guard.NextAggroScanMs = 0;
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(player.ObjectId, guard.AggroTargetId);
        player.Karma = 0;
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, guard.AggroTargetId);
    }

    [Fact]
    public async Task Guard_returns_toward_spawn_after_pk_dies()
    {
        const int px = -84_309, py = 242_995, pz = -3_700;
        const int guardId = 9_100_550;
        var swordGuard = SpawnCatalog.FromTemplate(
            guardId,
            NpcCatalog.LoadDefault().ById[30042],
            px + 45,
            py,
            pz,
            heading: 0);
        var map = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["guardret"] = new("guardret", true, [swordGuard]),
        });
        var clock = new MutableClock();
        var bench = new WorldBench(
            LoadTestCombatSettings.Disabled,
            spawns: map,
            mapId: "guardret",
            geo: GeoEngine.Empty,
            clock: () => clock.Now,
            combatRandom: new AlwaysRoll());
        var actor = await bench.EnterAsync(
            "guardret", "PkHero", classId: HumanClasses.Fighter,
            x: px, y: py, z: pz);
        var world = bench.World;
        var player = actor.Player;
        player.Karma = 200;
        player.MaxHp = 80;
        player.CurHp = 80;
        PrimeGuardScan(world, guardId);
        Assert.True(world.TryGetEntityById(guardId, out var guard));
        int homeX = guard.HomeX, homeY = guard.HomeY;
        await AdvanceCombatTickAsync(world, clock);
        world.TeleportPlayer(actor.Session, guard.X - 35, guard.Y, guard.Z);
        for (int i = 0; i < 200 && player.CurHp > 0; i++)
            await AdvanceCombatTickAsync(world, clock);
        Assert.True(player.Dead || player.CurHp <= 0);
        for (int i = 0; i < 120; i++)
            await AdvanceCombatTickAsync(world, clock);
        Assert.Equal(0, guard.AggroTargetId);
        Assert.True(guard.ReturningHome || (guard.X == homeX && guard.Y == homeY));
    }

    [Fact]
    public async Task Siege_guard_npc_type_does_not_karma_scan()
    {
        using var rig = new Rig("siegeG", "siegeG");
        var (_, probe) = await rig.EnterAsync(Map("siegeG"));
        var siegeDef = new SpawnNpcDefinition(9_100_560, 35010, "Court Guard", probe.X + 60, probe.Y, probe.Z, 0,
            true, 5000, 120f, 50f, 0, 0, "Court Guard", "SiegeGuard", Level: 80, Aggressive: false, AggroRange: 1000);
        var (world, player) = await rig.EnterAsync(Map("siegeG", siegeDef));
        player.Karma = 500;
        PrimeGuardScan(world, 9_100_560);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(9_100_560, out var siegeGuard));
        Assert.Equal(0, siegeGuard.AggroTargetId);
    }

    [Fact]
    public async Task Guard_does_not_aggro_dead_pk_player()
    {
        using var rig = new Rig("deadPk", "deadPk");
        var (_, probe) = await rig.EnterAsync(Map("deadPk"));
        var (world, player) = await rig.EnterAsync(Map("deadPk", Leon(9_100_570, probe.X + 50, probe.Y, probe.Z)));
        player.Karma = 200;
        player.Dead = true;
        player.CurHp = 0;
        PrimeGuardScan(world, 9_100_570);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(9_100_570, out var guard));
        Assert.Equal(0, guard.AggroTargetId);
    }

    [Fact]
    public async Task Guard_aggroes_invul_pk_without_dealing_damage()
    {
        using var rig = new Rig("invulPk", "invulPk");
        var (_, probe) = await rig.EnterAsync(Map("invulPk"));
        var (world, player) = await rig.EnterAsync(Map("invulPk", Leon(9_100_580, probe.X + 40, probe.Y, probe.Z)));
        player.Karma = 150;
        player.MaxHp = 600;
        player.CurHp = 600;
        player.Invulnerable = true;
        PrimeGuardScan(world, 9_100_580);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(9_100_580, out var guard));
        Assert.Equal(player.ObjectId, guard.AggroTargetId);
        world.TeleportPlayer(player.Session!, guard.X - 35, guard.Y, guard.Z);
        int hp0 = player.CurHp;
        for (int i = 0; i < 160; i++)
        {
            await world.RunCombatTickAsync(CancellationToken.None);
            if (player.CurHp < hp0)
                break;
        }

        Assert.Equal(hp0, player.CurHp);
    }

    [Fact]
    public async Task Guard_retaliates_when_innocent_player_attacks()
    {
        using var rig = new Rig("retaliate", "retaliate");
        var (_, probe) = await rig.EnterAsync(Map("retaliate"));
        var (world, player) = await rig.EnterAsync(Map("retaliate", Leon(9_100_590, probe.X + 30, probe.Y, probe.Z)));
        player.Karma = 0;
        PrimeGuardScan(world, 9_100_590);
        Assert.True(world.TryGetEntityById(9_100_590, out var guard));
        Assert.Equal(0, guard.AggroTargetId);
        world.ApplyNpcDamageOnStep(player, guard, 50);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(player.ObjectId, guard.AggroTargetId);
    }

    [Fact]
    public async Task Killing_guard_awards_no_exp()
    {
        using var rig = new Rig("noExpGuard", "noExpGuard");
        var (_, probe) = await rig.EnterAsync(Map("noExpGuard"));
        var squishGuard = new SpawnNpcDefinition(9_100_600, 30040, "Leon", probe.X + 35, probe.Y, probe.Z, 0,
            false, 40, 160f, 50f, 0, 0, "Guard", "Guard", Level: 80, Aggressive: false, AggroRange: 1000, Exp: 0);
        var (world, player) = await rig.EnterAsync(Map("noExpGuard", squishGuard));
        long exp0 = player.Exp;
        Assert.True(world.TryGetEntityById(9_100_600, out var guard));
        world.ApplyNpcDamageOnStep(player, guard, guard.MaxHp + 10);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(guard.Dead || guard.CurHp <= 0);
        Assert.Equal(exp0, player.Exp);
        Assert.Equal(0, guard.RewardExp);
    }
}
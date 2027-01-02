using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.Npcs;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>Monastery</c> + <c>SeeThroughSilentMove</c> (#1734 PR1).</summary>
public sealed class MonasteryAndSilentMoveAiTests
{
    const int SilentMove = 221;
    const int ShortSword = 1;

    static SpawnCatalog Map(string id, params SpawnNpcDefinition[] npcs) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [id] = new(id, true, npcs) });

    static SpawnNpcDefinition FromTemplate(int objectId, int npcId, int x, int y, int z)
    {
        var template = NpcCatalog.LoadDefault().ById[npcId];
        return SpawnCatalog.FromTemplate(objectId, template, x, y, z, heading: 0);
    }

    static void PrimeAggroScan(ZoneWorld world, params int[] npcObjectIds)
    {
        foreach (int id in npcObjectIds)
        {
            if (!world.TryGetEntityById(id, out var npc))
                continue;
            npc.GlobalAggro = 0;
            npc.NextAggroScanMs = 0;
        }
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
            var reg = _login.Register(acct, "passpass1234");
            Assert.True(reg.Ok, reg.Message);
            var created = _login.CreateHuman(acct, "MoSHero", HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            _characterName = created.Value!.Name;
        }

        public async Task<(ZoneWorld world, ZoneEntity player, NetBridgeRecorder? rec)> EnterAsync(
            SpawnCatalog catalog,
            bool recordSays = false)
        {
            ZoneHandoffTestKit.ReassertZoneId(_zoneId);
            NetBridgeRecorder? rec = null;
            IWorldEventPublisher? bridge = null;
            if (recordSays)
                (bridge, rec) = NetBridgeRecorder.Create();

            var world = ZoneHandoffTestKit.OwnForZone(_zoneId, new ZoneWorld(
                loadTestCombat: LoadTestCombatSettings.Disabled,
                expertisePenalty: true,
                trainerSpLearn: true,
                adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
                accounts: _store,
                spawnCatalog: catalog,
                activeMapId: _mapId,
                ledgerJournal: new MemoryLedgerJournal()));
            if (bridge != null)
                world.NetBridge = bridge;

            var play = _login.Play(_account, "passpass1234", _characterName, HumanClasses.Fighter);
            Assert.True(play.Ok && play.Value != null, play.Message);
            var session = new ZoneSession();
            ZoneHandoffTestKit.BindSessionFromHandoff(session, _store, world.SessionOwner, play.Value!, DateTimeOffset.UtcNow, world);
            Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
            Assert.True(world.TryGetLivePlayer(session, out var player));
            return (world, player, rec);
        }

        public void Dispose() => _zonePin.Dispose();
    }

    [Fact]
    public async Task Monastery_monk_ignores_unarmed_player()
    {
        using var rig = new Rig("mosu1734", "mosu1734");
        int monkId = 9_200_001;
        var (_, probe, _) = await rig.EnterAsync(Map("mosu1734"));
        var (world, player, _) = await rig.EnterAsync(Map("mosu1734",
            FromTemplate(monkId, 22124, probe.X + 80, probe.Y, probe.Z)));
        if (player.Inventory?.GetEquipped(PaperdollSlot.RHand) is { } weapon)
            player.Inventory.Unequip(weapon);
        PrimeAggroScan(world, monkId);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(monkId, out var monk));
        Assert.Equal(0, monk.AggroTargetId);
    }

    [Fact]
    public async Task Monastery_monk_aggros_armed_player_with_shout()
    {
        using var rig = new Rig("mosa1734", "mosa1734");
        int monkId = 9_200_002;
        var (_, probe, _) = await rig.EnterAsync(Map("mosa1734"));
        var (world, player, rec) = await rig.EnterAsync(Map("mosa1734",
            FromTemplate(monkId, 22125, probe.X + 80, probe.Y, probe.Z)), recordSays: true);
        player.Inventory!.Equip(player.Inventory.Add(ShortSword));
        PrimeAggroScan(world, monkId);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(monkId, out var monk));
        Assert.Equal(player.ObjectId, monk.AggroTargetId);
        var say = Assert.Single(rec!.Says());
        Assert.Contains("weapon", say.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SeeThroughSilentMove_mob_aggros_silent_move_player()
    {
        using var rig = new Rig("stsy1734", "stsy1734");
        int eliteId = 9_200_010;
        var (_, probe, _) = await rig.EnterAsync(Map("stsy1734"));
        var (world, player, _) = await rig.EnterAsync(Map("stsy1734",
            FromTemplate(eliteId, 18001, probe.X + 80, probe.Y, probe.Z)));
        player.KnownSkills[SilentMove] = 1;
        Assert.Null(await world.TrySkillUseAsync(player.Session!, SilentMove, 0, CancellationToken.None));
        Assert.True(world.TryGetEntityById(eliteId, out var elite));
        Assert.True(elite.SeeThroughSilentMove);
        PrimeAggroScan(world, eliteId);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(player.ObjectId, elite.AggroTargetId);
    }

    [Fact]
    public async Task Normal_aggressive_mob_ignores_silent_move_player()
    {
        using var rig = new Rig("stsn1734", "stsn1734");
        int mobId = 9_200_020;
        var (_, probe, _) = await rig.EnterAsync(Map("stsn1734"));
        var (world, player, _) = await rig.EnterAsync(Map("stsn1734",
            FromTemplate(mobId, 22123, probe.X + 80, probe.Y, probe.Z)));
        player.KnownSkills[SilentMove] = 1;
        Assert.Null(await world.TrySkillUseAsync(player.Session!, SilentMove, 0, CancellationToken.None));
        PrimeAggroScan(world, mobId);
        await world.RunCombatTickAsync(CancellationToken.None);
        Assert.True(world.TryGetEntityById(mobId, out var mob));
        Assert.False(mob.SeeThroughSilentMove);
        Assert.Equal(0, mob.AggroTargetId);
    }
}
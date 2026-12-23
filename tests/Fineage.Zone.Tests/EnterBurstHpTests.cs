using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.Interest;
using Fineage.Zone.Net;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;
using PlayerStatsMsg = Fineage.Net.Contract.PlayerStatsMsg;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1218: a freshly created character entered at 0 HP and never regenerated. The enter-self frames were projected
/// off the simulation tick from the loaded body before its HP was restored, and the projection freshness check does
/// not look at vitals, so the stale zero was shipped while the server sat at full HP.
/// <para>
/// These tests use the production path end to end — a real Net host, a real lobby ticket, a real <c>EnterWorld</c>
/// request — and assert on the frames decoded off the socket. There is deliberately no test hook into the projection:
/// the ordering pinned here is the one an operator sees, and a prod-code seam for it would be the same disease the
/// #1219 cleanup removes (TrySetPlayerDead, KillPlayerByNpcOnStep).
/// </para>
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class EnterBurstHpTests
{
    sealed class Rig : IAsyncDisposable
    {
        readonly IHandoffStore _handoff;
        readonly CancellationTokenSource _exchange = NetTestDeadline.Exchange();

        Rig(MemoryAccountStore store, NetZoneHost host, IHandoffStore handoff)
        {
            Store = store;
            Host = host;
            _handoff = handoff;
        }

        CancellationToken Ct => _exchange.Token;

        public MemoryAccountStore Store { get; }
        public NetZoneHost Host { get; }

        LoginService Lobby => new(Store, _handoff, WorldStatePunishments.Gate(Store), LoginServiceDependencies.Create(TimeProvider.System));

        public static async Task<Rig> StartAsync(LoadTestCombatSettings loadTestCombat)
        {
            // One store for the lobby and the zone: the character the lobby creates is the row the zone loads.
            var store = MemoryAccountStore.InMemory();
            string zoneId = ZoneHandoffTestKit.AllocateZoneId();
            var world = TestZoneWorld.Own(new ZoneWorld(
                loadTestCombat,
                expertisePenalty: true,
                trainerSpLearn: true,
                aoi: new RangeAoi(NetMoveVisibilityRig.Range),
                accounts: store,
                spawnCatalog: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
                {
                    [SpawnCatalog.DefaultMapId] = new(SpawnCatalog.DefaultMapId, true, [])
                }),
                geo: GeoEngine.Empty,
                ledgerJournal: new MemoryLedgerJournal(),
                allowAmbientBoats: false, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
            world.SessionOwner = zoneId;
            var handoff = ZoneHandoffTestKit.HandoffStore(store, world);
            var host = await NetZoneHost.StartAsync(world, store, handoff);
            return new Rig(store, host, handoff);
        }

        public HandoffTicket CreateHuman(string account, string name)
        {
            // Real lobby creation, so the row carries the HP the creation pipeline wrote.
            Lobby.Register(account, "passpass1234");
            var created = Lobby.CreateHuman(account, name, HumanClasses.Fighter,
                race: HumanClasses.RaceHuman, sex: HumanClasses.SexMale);
            Assert.True(created.Ok, $"lobby refused to create {name}: {created.Code}");
            return Play(account, name);
        }

        public HandoffTicket Play(string account, string name)
        {
            var play = Lobby.Play(account, "passpass1234", name, HumanClasses.Fighter);
            Assert.True(play.Ok && play.Value != null, $"lobby refused the play of {name}");
            return play.Value!;
        }

        /// <summary>Logs in over the wire; <see cref="NetZoneSession.EnterFrames"/> is the enter burst the client got.</summary>
        public async Task<NetZoneSession> EnterAsync(HandoffTicket ticket)
        {
            var session = await Host.ConnectAsync();
            await session.HelloAsync(Ct);
            await session.AuthWithTicketAsync(ticket.Account, ticket.Token, Ct);
            await session.EnterWorldAsync(Ct);
            Assert.NotEqual(0UL, session.EnteredEntityValue);
            return session;
        }

        /// <summary>
        /// Closes the socket and waits for the server's leave to finish, so its character write is not still in flight
        /// while the test rewrites the row. This is the presence hub's own fact, not a sleep.
        /// </summary>
        public async Task LeaveAsync(NetZoneSession session)
        {
            int objectId = (int)session.EnteredEntityValue;
            await session.DisposeAsync();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 5000 && Host.IsRegistered(objectId))
                await Task.Delay(5, Ct);
            Assert.False(Host.IsRegistered(objectId), $"leave for {objectId} never detached");
        }

        public async ValueTask DisposeAsync()
        {
            _exchange.Dispose();
            await Host.DisposeAsync();
        }
    }

    /// <summary>The self row of the burst, keyed by the entity value the session entered as.</summary>
    static T SelfOf<T>(NetZoneSession session, ushort opcode, Func<ReadOnlySpan<byte>, T> decode, Func<T, ulong> entityOf)
    {
        var decoded = session.EnterFrames
            .Where(f => f.Opcode == opcode)
            .Select(f => decode(f.Payload));
        return Assert.Single(decoded, m => entityOf(m) == session.EnteredEntityValue);
    }

    static EntitySpawnMsg SpawnOf(NetZoneSession session) =>
        SelfOf(session, NetOpcode.EntitySpawn, NetCodec.DecodeEntitySpawn, m => m.EntityValue);

    static PlayerStatsMsg StatsOf(NetZoneSession session) =>
        SelfOf(session, NetOpcode.PlayerStats, NetCodec.DecodePlayerStats, m => m.EntityValue);

    static UserInfoNetMsg UserInfoOf(NetZoneSession session) =>
        SelfOf(session, NetOpcode.UserInfo, NetCodec.DecodeUserInfo, m => m.EntityValue);

    [Fact]
    public async Task A_new_character_bursts_with_full_hp_and_not_zero()
    {
        await using var rig = await Rig.StartAsync(LoadTestCombatSettings.Disabled);
        var ticket = rig.CreateHuman("newchar", "Newchar");
        await using var session = await rig.EnterAsync(ticket);

        var spawn = SpawnOf(session);
        Assert.False(spawn.Dead, "a new character is not a corpse");
        Assert.True(spawn.MaxHp > 0, "the spawn must carry the real maximum");
        Assert.Equal(spawn.MaxHp, spawn.CurHp);

        var stats = StatsOf(session);
        Assert.Equal(spawn.MaxHp, stats.MaxHp);
        Assert.Equal(spawn.CurHp, stats.Hp);
        Assert.True(stats.Hp > 0, "PlayerStats.Hp was 0: the burst was projected before the HP was on the body");

        var user = UserInfoOf(session);
        Assert.True(user.CurHp > 0, "UserInfo.CurHp was 0: the burst was projected before the HP was on the body");
        Assert.Equal(spawn.CurHp, user.CurHp);
        Assert.Equal(spawn.MaxHp, user.MaxHp);
    }

    [Fact]
    public async Task A_wounded_relogin_bursts_the_stored_bar_not_zero()
    {
        await using var rig = await Rig.StartAsync(LoadTestCombatSettings.Disabled);
        var ticket = rig.CreateHuman("wounded", "Wounded");

        int maxHp;
        int maxMp;
        var first = await rig.EnterAsync(ticket);
        maxHp = SpawnOf(first).MaxHp;
        maxMp = UserInfoOf(first).MaxMp;
        // Real teardown: the disconnect runs the zone's leave, which persists the bar and frees the character id.
        await rig.LeaveAsync(first);

        // A quarter bar is what the next login reads off the row.
        int storedHp = Math.Max(1, maxHp / 4);
        Assert.True(rig.Store.TrySaveVitals(ticket.Account, ticket.CharacterId, default, storedHp, maxMp, 0));

        await using var second = await rig.EnterAsync(rig.Play(ticket.Account, ticket.CharacterName));
        Assert.Equal(storedHp, SpawnOf(second).CurHp);
        Assert.Equal(storedHp, StatsOf(second).Hp);
        Assert.Equal(storedHp, UserInfoOf(second).CurHp);
    }

    /// <summary>
    /// The soak path over the wire: a driven world (the host pumps commands), the load-test combat profile gate on,
    /// and a load-test account. Enter must admit the bot and the burst must carry the derived body (Warlord class,
    /// combat level, rotation skills) — before the fix the off-thread load threw on the affinity check and every
    /// arena bot was refused at enter; a projection that predates the profile would ship the pre-profile body.
    /// </summary>
    [Fact]
    public async Task A_load_test_bot_bursts_the_derived_combat_profile()
    {
        // The gate is this world's own configuration, passed in explicitly: no env vars, so a parallel world
        // in the same process can neither see nor lose this bot's profile.
        var loadTestCombat = new LoadTestCombatSettings(enabled: true, teleportEnabled: false, accountPrefix: "loadbot");
        await using var rig = await Rig.StartAsync(loadTestCombat);
        var ticket = rig.CreateHuman("loadbot1", "Loadbot1");
        await using var session = await rig.EnterAsync(ticket);

        var spawn = SpawnOf(session);
        Assert.Equal(LoadTestCombatSettings.WarlordClassId, spawn.ClassId);
        Assert.Equal(LoadTestCombatSettings.CombatLevel, spawn.Level);
        Assert.Equal(spawn.MaxHp, spawn.CurHp);

        var stats = StatsOf(session);
        Assert.Equal(LoadTestCombatSettings.CombatLevel, stats.Level);
        Assert.Equal(spawn.CurHp, stats.Hp);

        var skills = session.EnterFrames
            .Where(f => f.Opcode == NetOpcode.SkillList)
            .Select(f => NetCodec.DecodeSkillList(f.Payload))
            .Single(m => m.Skills.Length > 0);
        foreach (int skillId in LoadTestCombatSettings.RequiredSkillIds)
            Assert.Contains(skills.Skills, s => s.SkillId == skillId);
    }
}

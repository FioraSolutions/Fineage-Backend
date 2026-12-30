using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Regression for #1394: physical Raid Curse (skill 4515, abnormal <c>TURN_STONE</c> / Petrification) must survive
/// disconnect/reconnect and block both <c>MoveInput</c> and <c>ValidatePosition</c> drift immediately after enter-world.
/// Magic raid curse (4215, <c>SILENCE_ALL</c>) is a separate skill and does not immobilize.
/// </summary>
public sealed class RaidCurseRelogIssue1394Tests
{
    const int RaidCursePhysical = 4515;
    const int RaidCurseMagic = 4215;

    [Fact]
    public void Physical_raid_curse_4515_interlude_data_is_turn_stone_not_separate_stun_root_slots()
    {
        var skill = GameData.LoadDefault().Skills.Require(RaidCursePhysical);
        Assert.Equal("TURN_STONE", skill.AbnormalType);
        Assert.Equal(120, skill.AbnormalTimeSeconds);
        Assert.False(skill.CanBeDispeled);

        var magic = GameData.LoadDefault().Skills.Require(RaidCurseMagic);
        Assert.Equal("SILENCE_ALL", magic.AbnormalType);
        Assert.NotEqual(skill.AbnormalType, magic.AbnormalType);
    }

    [Fact]
    public async Task Driven_world_relog_after_TryApplyRaidCurse_restores_4515_and_validate_position_uses_cc_tolerance()
    {
        var raid = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Npc,
            NpcType = "RaidBoss",
            Attackable = true,
            Level = 30,
            MaxHp = 10_000,
            CurHp = 10_000
        };

        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer me = await bench.EnterAsync(account: "rc1394vp", name: "RaidedVp", level: 39);
        Assert.True(bench.World.TryApplyRaidCurse(raid, me.Player, magicSkill: false));
        Assert.Contains(me.Player.Abnormals, a => a.Id == RaidCursePhysical);
        await bench.World.LeaveAsync(me.Session, CancellationToken.None);

        await using var driven = DrivenRelogSimulation.Start(bench.World);
        var relog = RelogSession(me);
        Assert.True(await driven.EnterAsync(relog), relog.EnterRefusal);

        bench.World.RunOnWorldThread(() =>
        {
            Assert.True(bench.World.TryGetLivePlayerById(relog.ObjectId, out var live));
            Assert.True(ZoneWorld.IsImmobilized(live));
            Assert.Contains(live.Abnormals, a => a.Id == RaidCursePhysical && a.Slot == "TURN_STONE");
        });

        Assert.Null(await bench.World.ExecuteAsync(relog,
            new ValidatePositionCommand(relog.X + 1, relog.Y, relog.Z), CancellationToken.None));

        string? drift = await bench.World.ExecuteAsync(relog,
            new ValidatePositionCommand(relog.X + 80, relog.Y, relog.Z), CancellationToken.None);
        Assert.Matches("^position drift dxy=\\d+ dz=\\d+$", drift);

        Assert.Equal(ActionProtocol.Immobilized,
            await bench.World.ExecuteAsync(relog, new MoveCommand(relog.X + 200, relog.Y, relog.Z),
                CancellationToken.None));
    }

    static SpawnCatalog PlayerOnlyMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["raid_curse_relog"] = new("raid_curse_relog", true, [])
        });

    static async Task<NetZoneHost> StartPlayerOnlyNetHostAsync()
    {
        var store = MemoryAccountStore.InMemory();
        var world = TestZoneWorld.Own(new ZoneWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            ledgerJournal: new MemoryLedgerJournal(),
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate,
            spawnCatalog: PlayerOnlyMap(),
            activeMapId: "raid_curse_relog"));
        return await NetZoneHost.StartAsync(world, store);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Net_relog_under_persisted_4515_blocks_MoveInput_and_ValidatePosition_immediately()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await StartPlayerOnlyNetHostAsync();
        const string account = "rc1394net";
        const string hero = "CursedRelog";
        SeedFighter(host, account, hero);

        await using (var first = await host.ConnectAsync())
        {
            await first.HelloAsync(timeout.Token);
            await first.AuthWithTicketAsync(account, PlayTicket(host, account).Token, timeout.Token);
            await first.EnterWorldAsync(timeout.Token);
            int id = (int)first.EnteredEntityValue;
            host.World.RunOnWorldThread(() =>
            {
                Assert.True(host.World.TryGetLivePlayerById(id, out var player));
                player.Level = 39;
                var raid = new ZoneEntity
                {
                    ObjectId = 9001,
                    Kind = ZoneEntityKind.Npc,
                    NpcType = "RaidBoss",
                    Attackable = true,
                    Level = 30,
                    MaxHp = 10_000,
                    CurHp = 10_000
                };
                Assert.True(host.World.TryApplyRaidCurse(raid, player, magicSkill: false));
            });
            await first.DisconnectAsync();
        }

        await using var second = await host.ConnectAsync();
        await second.HelloAsync(timeout.Token);
        await second.AuthWithTicketAsync(account, PlayTicket(host, account).Token, timeout.Token);
        await second.EnterWorldAsync(timeout.Token);
        int relogId = (int)second.EnteredEntityValue;
        Assert.True(relogId > 0);

        host.World.RunOnWorldThread(() =>
        {
            Assert.True(host.World.TryGetLivePlayerById(relogId, out var player));
            Assert.True(ZoneWorld.IsImmobilized(player));
            Assert.Contains(player.Abnormals, a => a.Id == RaidCursePhysical);
        });

        (int sx, int sy, int sz) = host.World.RunOnWorldThread(() =>
        {
            Assert.True(host.World.TryGetLivePlayerById(relogId, out var player));
            return (player.X, player.Y, player.Z);
        });

        await second.SendAsync(
            NetOpcode.MoveInput,
            NetCodec.EncodeMoveInput(new MoveInputMsg { DestX = sx + 250, DestY = sy, DestZ = sz }),
            timeout.Token);
        host.World.StepSimulation();
        var moveEnv = await second.ExpectAsync(NetOpcode.MoveState, timeout.Token);
        var move = NetCodec.DecodeMoveState(moveEnv.Payload);
        Assert.Equal((ulong)relogId, move.EntityValue);
        Assert.Equal(sx, move.OriginX);
        Assert.Equal(sx, move.DestX);

        await second.SendAsync(
            NetOpcode.ValidatePosition,
            NetCodec.EncodeValidatePosition(new ValidatePositionMsg { X = sx + 1, Y = sy, Z = sz }),
            timeout.Token);
        host.World.StepSimulation();
        var quiet = await second.DrainAsync(timeout.Token, quietMs: 80);
        Assert.DoesNotContain(quiet, f => f.Opcode == NetOpcode.PositionCorrection);

        await second.SendAsync(
            NetOpcode.ValidatePosition,
            NetCodec.EncodeValidatePosition(new ValidatePositionMsg { X = sx + 80, Y = sy, Z = sz }),
            timeout.Token);
        host.World.StepSimulation();
        var corrEnv = await second.ExpectAsync(NetOpcode.PositionCorrection, timeout.Token);
        var corr = NetCodec.DecodePositionCorrection(corrEnv.Payload);
        Assert.Equal((ulong)relogId, corr.EntityValue);
        Assert.Equal(sx, corr.X);
        Assert.Equal(sy, corr.Y);
    }

    static void SeedFighter(NetZoneHost host, string account, string hero)
    {
        var login = new LoginService(
            host.Store,
            host.Handoff,
            WorldStatePunishments.Gate(host.Store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "passpass1234").Ok);
        Assert.True(login.CreateHuman(account, hero, HumanClasses.Fighter).Ok);
    }

    static HandoffTicket PlayTicket(NetZoneHost host, string account)
    {
        var login = new LoginService(
            host.Store,
            host.Handoff,
            WorldStatePunishments.Gate(host.Store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var play = login.Play(account, "passpass1234", "CursedRelog", HumanClasses.Fighter);
        Assert.True(play.Ok && play.Value != null);
        return play.Value!;
    }

    static ZoneSession RelogSession(BenchPlayer player) =>
        ZoneHandoffTestKit.NewRelogSession(player, DateTimeOffset.UtcNow);

    sealed class DrivenRelogSimulation : IAsyncDisposable
    {
        readonly ZoneWorld _world;
        readonly CancellationTokenSource _shutdown = new();

        DrivenRelogSimulation(ZoneWorld world) => _world = world;

        public static DrivenRelogSimulation Start(ZoneWorld world)
        {
            world.DriveRegenAffinity();
            var driven = new DrivenRelogSimulation(world);
            world.StartSimulation(driven._shutdown.Token);
            return driven;
        }

        public Task<bool> EnterAsync(ZoneSession session) =>
            Task.Run(() => _world.TryEnterAsync(session, CancellationToken.None))
                .WaitAsync(TimeSpan.FromSeconds(30));

        public ValueTask DisposeAsync()
        {
            _shutdown.Cancel();
            return ValueTask.CompletedTask;
        }
    }
}
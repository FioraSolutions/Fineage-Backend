using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Protocol.Security;
using Fineage.Security.Gameplay;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>restoreEffects</c> on enter: persisted CC abnormals, production threading (#1394).
/// </summary>
public sealed class ZoneCrowdControlPersistTests
{
    public static TheoryData<int, string, bool, bool> PersistedCcSlots { get; } = new()
    {
        { 4515, "TURN_STONE", true, true },
        { 48, "STUN", true, true },
        { 1069, "SLEEP", true, true },
        { 279, "PARALYZE", true, true },
        { 107, "ROOT_MAGICALLY", true, false },
        { 65, "TURN_FLEE", false, false },
    };

    [Theory]
    [MemberData(nameof(PersistedCcSlots))]
    public async Task Driven_world_relog_with_stored_cc_enters_and_applies_move_gates(
        int skillId,
        string slot,
        bool blocksVoluntaryMove,
        bool blocksSkills)
    {
        string acct = $"ccsim{skillId}";
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        await SeedStoredAbnormalAsync(bench, acct, skillId, slot, level: 10);

        await using var driven = DrivenWorld.Start(bench);
        var relog = bench.Store.FindByName(acct, "Hero")!;
        var session = RelogSession(bench, relog);
        Assert.True(await driven.EnterAsync(session), session.EnterRefusal);
        var stored = bench.Store.FindById(acct, session.ObjectId)!;
        Assert.Contains(stored.Effects!, e => e.SkillId == skillId && e.IsEffect);

        if (blocksVoluntaryMove)
        {
            Assert.Equal(ActionProtocol.Immobilized,
                await SimMoveAsync(bench.World, session, session.X + 200, session.Y, session.Z));
        }

        if (blocksSkills)
        {
            Assert.Equal(SkillProtocol.Muted,
                await SimSkillAsync(bench.World, session, 3, session.ObjectId));
        }
    }

    [Fact]
    public async Task Driven_world_relog_under_raid_curse_enters_without_affinity_fault()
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
        BenchPlayer me = await bench.EnterAsync(account: "raidcurse", name: "Raided", level: 39);
        Assert.True(bench.World.TryApplyRaidCurse(raid, me.Player, magicSkill: false));
        await bench.World.LeaveAsync(me.Session, CancellationToken.None);

        await using var driven = DrivenWorld.Start(bench);
        var relog = Relog(me);
        Assert.True(await driven.EnterAsync(relog), relog.EnterRefusal);
        Assert.Equal(ActionProtocol.Immobilized,
            await SimMoveAsync(bench.World, relog, relog.X + 200, relog.Y, relog.Z));
    }

    [Fact]
    public async Task After_restored_cc_expires_in_driven_world_movement_returns()
    {
        long nowMs = 2_100_000_000_000;
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(Volatile.Read(ref nowMs)));

        BenchPlayer me = await bench.EnterAsync(account: "ccexpiresim", name: "Short", level: 10);
        long now = bench.Now().ToUnixTimeMilliseconds();
        Assert.True(ZoneAbnormals.Apply(me.Player.Abnormals, 4515, 99, durationSeconds: 2, nowUnixMs: now,
            skillLevel: 1, slot: "TURN_STONE"));
        await bench.World.LeaveAsync(me.Session, CancellationToken.None);

        await using var driven = DrivenWorld.Start(bench);
        var relog = Relog(me);
        Assert.True(await driven.EnterAsync(relog), relog.EnterRefusal);
        Assert.Equal(ActionProtocol.Immobilized,
            await SimMoveAsync(bench.World, relog, relog.X + 200, relog.Y, relog.Z));

        Interlocked.Add(ref nowMs, 5_000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Null(await SimMoveAsync(bench.World, relog, relog.X + 200, relog.Y, relog.Z));
    }

    [Fact]
    public async Task Validate_position_cc_tight_tolerance_and_anticheat()
    {
        var observer = new RecordingObserver();
        using var pipeline = new GameplaySecurityIngestionPipeline(observer, queueCapacity: 64);
        pipeline.Start();

        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        kit.World.UseGameplaySecurity(pipeline);
        var who = kit.Create(classId: 0, race: 0);
        var (session, player) = await kit.EnterAsync(who);
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.True(ZoneAbnormals.Apply(player.Abnormals, 4515, 99, durationSeconds: 120, nowUnixMs: now,
            skillLevel: 1, slot: "TURN_STONE"));

        await using var driven = DrivenWorld.Start(kit.World);
        Assert.Null(await kit.World.ExecuteAsync(session,
            new ValidatePositionCommand(session.X + 1, session.Y, session.Z), CancellationToken.None));

        string? drift = await kit.World.ExecuteAsync(session,
            new ValidatePositionCommand(session.X + 80, session.Y, session.Z), CancellationToken.None);
        Assert.Matches("^position drift dxy=\\d+ dz=\\d+$", drift);

        _ = await kit.World.ExecuteAsync(session,
            new ValidatePositionCommand(session.X + 2_000, session.Y, session.Z), CancellationToken.None);
        Assert.True(SpinWaitUntil(() => observer.Events.Any(e => e.Kind == GameplaySecurityEventKind.MovementAnomaly),
            TimeSpan.FromSeconds(3)),
            "extreme drift must still reach anticheat while CC-immobilized");
    }

    [Fact]
    public async Task Validate_position_fishing_keeps_normal_drift_while_frozen()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.True(ZoneAbnormals.Apply(player.Abnormals, 4515, 99, durationSeconds: 120, nowUnixMs: now,
            skillLevel: 1, slot: "TURN_STONE"));
        player.Fishing = true;

        await using var driven = DrivenWorld.Start(kit.World);
        int withinNormalDrift = ZoneWorld.ValidateCcImmobilizedMaxXyDrift + 10;
        Assert.Null(await kit.World.ExecuteAsync(session,
            new ValidatePositionCommand(session.X + withinNormalDrift, session.Y, session.Z),
            CancellationToken.None));
    }

    static async Task SeedStoredAbnormalAsync(
        WorldBench bench,
        string account,
        int skillId,
        string slot,
        int level)
    {
        BenchPlayer me = await bench.EnterAsync(account: account, name: "Hero", level: level);
        long now = bench.Now().ToUnixTimeMilliseconds();
        Assert.True(ZoneAbnormals.Apply(me.Player.Abnormals, skillId, 1, durationSeconds: 120, nowUnixMs: now,
            skillLevel: 1, slot: slot));
        me.Player.KnownSkills[3] = 1;
        await bench.World.LeaveAsync(me.Session, CancellationToken.None);
    }

    static ZoneSession Relog(BenchPlayer player) =>
        ZoneHandoffTestKit.NewRelogSession(player, DateTimeOffset.UtcNow);

    static ZoneSession RelogSession(WorldBench bench, CharacterRecord record)
    {
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(
            session, bench.Store, bench.World.SessionOwner, bench.World, record.Id, record.Account, record.Name, record.ClassId);
        return session;
    }

    static Task<string?> SimMoveAsync(ZoneWorld world, ZoneSession session, int destX, int destY, int destZ) =>
        world.ExecuteAsync(session, new MoveCommand(destX, destY, destZ), CancellationToken.None);

    static Task<string?> SimSkillAsync(ZoneWorld world, ZoneSession session, int skillId, int targetObjectId) =>
        world.ExecuteAsync(session, new SkillUseCommand(skillId, targetObjectId, CtrlPressed: false),
            CancellationToken.None);

    static bool SpinWaitUntil(Func<bool> predicate, TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
                return true;
            Thread.Sleep(10);
        }

        return predicate();
    }

    sealed class DrivenWorld : IAsyncDisposable
    {
        readonly ZoneWorld _world;
        readonly CancellationTokenSource _shutdown = new();

        DrivenWorld(ZoneWorld world) => _world = world;

        public static DrivenWorld Start(WorldBench bench) => Start(bench.World);

        public static DrivenWorld Start(ZoneWorld world)
        {
            world.DriveRegenAffinity();
            var driven = new DrivenWorld(world);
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

    sealed class RecordingObserver : IGameplaySecurityObserver
    {
        public List<GameplaySecurityEvent> Events { get; } = [];
        readonly object _gate = new();

        public void OnGameplaySecurityEvent(in GameplaySecurityEvent securityEvent)
        {
            lock (_gate)
                Events.Add(securityEvent);
        }
    }
}
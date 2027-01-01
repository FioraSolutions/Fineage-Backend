using Fineage.Accounts;
using Fineage.Game.Punishment;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Geo.ZoneTypes;
using Fineage.Zone.Olympiad;
using Fineage.Zone.Persistence;
using Fineage.Zone.Punishment;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Return (1050), Party Recall (1255), and Mobius <c>canEscape</c> / <c>no_escape</c> gates (#1396).</summary>
public sealed class ReturnSkillTests
{
    const int Return = 1050;
    const int PartyRecall = 1255;
    const int Fear = 1092;
    const int NoEscapeInsideX = -114_546, NoEscapeInsideY = -249_922, NoEscapeInsideZ = -2_950;
    const int GrandBossX = 200_918, GrandBossY = -126_815, GrandBossZ = 1_428;
    const int DuelX = NetTestKit.CombatX, DuelY = NetTestKit.CombatY, DuelZ = NetTestKit.CombatZ;
    const int WildernessX = 48_000, WildernessY = -100_000, WildernessZ = -3_500;
    /// <summary>Map cell for <see cref="WildernessX"/>/<see cref="WildernessY"/>; elf Return lands in this region's normals.</summary>
    const string ElfWildernessReturnRegion = "town_of_schuttgart";
    static readonly DateTimeOffset OlympiadEvening = new(2026, 10, 28, 18, 30, 0, TimeSpan.Zero);
    const int OlympiadDuelist = 88;
    static readonly ZoneAdminPolicy KukAdmin = ZoneTestAdminPolicy.FromGrants(["KuK"]);
    static readonly CancellationToken Ct = CancellationToken.None;

    static NetBridgeRecorder Recorder(NetTestKit kit)
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return rec;
    }

    static void GrantReturn(ZoneEntity player, int level = 2, int mp = 500)
    {
        player.KnownSkills[Return] = level;
        player.CurMp = mp;
    }

    static void GrantPartyRecall(ZoneEntity player, int level = 1, int mp = 500)
    {
        player.KnownSkills[PartyRecall] = level;
        player.CurMp = mp;
    }

    /// <summary>Elven starter spawn is already on a town respawn — escapes there do not move the player.</summary>
    static void TeleportToWilderness(ZoneWorld world, ZoneSession session, ZoneEntity entity, int dx = 0, int dy = 0)
    {
        world.TeleportPlayer(session, WildernessX + dx, WildernessY + dy, WildernessZ);
    }

    static MapRespawnPoint[] ElfWildernessNormalRespawns()
    {
        var region = MapRegionCatalog.LoadDefault().ByName(ElfWildernessReturnRegion)
            ?? throw new InvalidOperationException(
                $"map-regions.json is missing region '{ElfWildernessReturnRegion}' for wilderness Return assertions");
        var normals = region.RespawnPoints
            .Where(p => !p.IsChaotic && string.Equals(p.Kind, "normal", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.NotEmpty(normals);
        return normals;
    }

    static void PrepareElfWilderness(ZoneWorld world, ZoneSession session, ZoneEntity player, NetBridgeRecorder? rec = null,
        int dx = 0, int dy = 0)
    {
        TeleportToWilderness(world, session, player, dx, dy);
        Assert.Null(player.PendingHit);
        var normals = ElfWildernessNormalRespawns();
        Assert.DoesNotContain(normals, p => p.X == player.X && p.Y == player.Y);
        if (rec != null)
        {
            lock (rec.Calls)
                rec.Calls.Clear();
        }
    }

    static void AssertOnElfWildernessReturnTown(ZoneEntity player) =>
        AssertOnElfWildernessReturnTown(player, ElfWildernessNormalRespawns());

    static void AssertOnElfWildernessReturnTown(ZoneEntity player, MapRespawnPoint[] normals)
    {
        Assert.Contains(normals, p => p.X == player.X && p.Y == player.Y && p.Z == player.Z);
    }

    static void ApplyFear(ZoneEntity player, long nowUnixMs)
    {
        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = Fear,
            SkillLevel = 1,
            Value = 1,
            Slot = "TURN_FLEE",
            ExpiresAtUnixMs = nowUnixMs + 60_000
        });
    }

    static async Task FormPartyAsync(NetTestKit kit, ZoneSession leaderS, ZoneEntity leader, ZoneSession mateS, ZoneEntity mate)
    {
        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, mate.ObjectId, 0, Ct));
        Assert.Null(await kit.World.TryPartyAnswerAsync(mateS, leader.ObjectId, 1, Ct));
    }

    [Fact]
    public void Escape_effect_row_is_catalogued_for_return()
    {
        var effects = Fineage.Zone.Combat.SkillEffectCatalog.LoadDefault();
        Assert.True(effects.TryEscape(Return, out var row));
        Assert.Equal("TOWN", row.ReadExtra("escapeType"), ignoreCase: true);
    }

    [Fact]
    public void No_escape_zone_10501_is_loaded_and_covers_the_test_point()
    {
        Assert.True(ZoneTypeRegistry.SharedDefault.HasId(10501));
        Assert.True(ZoneTypeRegistry.SharedDefault.ContainsId(10501, NoEscapeInsideX, NoEscapeInsideY, NoEscapeInsideZ));
    }

    [Fact]
    public async Task Return_lv2_cast_teleports_to_nearest_town_at_hit_time()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantReturn(player);
        int beforeX = player.X, beforeY = player.Y;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));

        Assert.Equal((beforeX, beforeY), (player.X, player.Y));
        var cast = Assert.IsType<MagicSkillUseMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)))[1]);
        Assert.Equal(Return, cast.SkillId);
        Assert.InRange(cast.HitTimeMs, 1_000, 25_000);

        await kit.World.CompleteCastNowAsync(session);

        var regions = MapRegionCatalog.LoadDefault();
        var rules = kit.World.ZoneRules.Query(beforeX, beforeY, player.Z, player.Race);
        var town = !string.IsNullOrEmpty(rules.RespawnPoint)
            ? regions.ByName(rules.RespawnPoint) ?? regions.At(beforeX, beforeY) ?? regions.Fallback
            : regions.At(beforeX, beforeY) ?? regions.Fallback;
        Assert.Contains(town.RespawnPoints, pt =>
            !pt.IsChaotic && pt.Kind == "normal" && pt.X == player.X && pt.Y == player.Y && pt.Z == player.Z);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo)));
    }

    [Fact]
    public async Task Return_refuses_when_mp_is_too_low()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantReturn(player, mp: 1);

        Assert.Equal(SkillProtocol.Mp, await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Return_cast_interrupted_by_damage_does_not_teleport()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantReturn(player);
        player.CurHp = player.MaxHp = 50_000;
        int beforeX = player.X, beforeY = player.Y;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
        for (int i = 0; i < 20 && player.PendingHit != null; i++)
            kit.World.ApplyPlayerHitOnStep(player, 40_000);
        Assert.Null(player.PendingHit);

        await kit.World.CompleteCastNowAsync(session);
        Assert.Equal((beforeX, beforeY), (player.X, player.Y));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)));
    }

    [Fact]
    public async Task Return_refuses_inside_a_no_escape_zone()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18, x: NoEscapeInsideX, y: NoEscapeInsideY, z: NoEscapeInsideZ);
        GrantReturn(player);

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Return_refuses_in_active_duel()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty);
        var a = await bench.EnterAsync("retduela", "RetDuelA", level: 60, x: DuelX, y: DuelY, z: DuelZ);
        var b = await bench.EnterAsync("retduelb", "RetDuelB", level: 60, x: DuelX + 100, y: DuelY, z: DuelZ);
        Assert.Null(await bench.World.TryDuelCommandAsync(a.Session, new DuelCommandNetMsg
        {
            Kind = DuelCommandKind.Request,
            TargetName = b.Player.Name
        }, Ct));
        Assert.Null(await bench.World.TryDuelCommandAsync(b.Session, new DuelCommandNetMsg
        {
            Kind = DuelCommandKind.Answer,
            Response = 1
        }, Ct));
        for (int i = 0; i < 8; i++)
        {
            clock.Now = clock.Now.AddSeconds(1);
            bench.World.AdvanceDuels();
        }

        Assert.Equal(DuelFighterState.Duelling, a.Player.DuelState);
        Assert.NotEqual(0, a.Player.DuelId);
        GrantReturn(a.Player);
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await bench.World.TrySkillUseAsync(a.Session, Return, 0, Ct));
    }

    [Fact]
    public async Task Return_refuses_while_feared()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantReturn(player);
        ApplyFear(player, kit.Now.ToUnixTimeMilliseconds());

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Return_refuses_in_grand_boss_zone()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantReturn(player);
        kit.World.BossZoneAllowPlayerEntry(110010, player, durationSeconds: 30);
        kit.World.TeleportPlayer(session, GrandBossX, GrandBossY, GrandBossZ);
        Assert.True(PlayerZoneChecks.IsInGrandBossZone(kit.World, player.ObjectId));

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Return_refuses_while_jailed()
    {
        var manager = new PunishmentManager(
            new StoredPunishmentStore(WorldStateStore.FromDocuments()),
            JailZoneCatalog.LoadDefault(),
            GmAuditLog.ForStateDirectory(Path.Combine(Path.GetTempPath(), "fineage-ret-" + Guid.NewGuid().ToString("N"))));
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, adminPolicy: KukAdmin, punishments: manager);
        var gm = await bench.EnterAsync(account: "KuK", name: "KuK");
        var target = await bench.EnterAsync(name: "JailedReturn", x: DuelX, y: DuelY, z: DuelZ);
        Assert.Null(await gm.BypassAsync(0, $"admin_jail {target.Player.Name} 30"));
        Assert.True(PlayerZoneChecks.IsPlayerJailed(bench.World, target.ObjectId));
        GrantReturn(target.Player);

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await bench.World.TrySkillUseAsync(target.Session, Return, 0, Ct));
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task Return_refuses_in_olympiad_arena()
    {
        var clock = OlympiadEvening;
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock,
            olympiadSettings: new OlympiadSettings { ClassedMin = 2, WaitSeconds = 5 },
            simulationSeed: 42);
        var one = await bench.EnterAsync("retoly1", "RetOly1", classId: OlympiadDuelist, level: 78);
        var two = await bench.EnterAsync("retoly2", "RetOly2", classId: OlympiadDuelist, level: 78);
        bench.World.TrySetNoble(one.ObjectId, true);
        bench.World.TrySetNoble(two.ObjectId, true);
        Assert.Null(await bench.World.TryOlympiadRegisterAsync(one.Session, new OlympiadRegisterRequestMsg { Classed = 1 }, Ct));
        Assert.Null(await bench.World.TryOlympiadRegisterAsync(two.Session, new OlympiadRegisterRequestMsg { Classed = 1 }, Ct));
        clock = OlympiadEvening.AddSeconds(61);
        await bench.World.AdvanceOlympiadAsync(Ct);
        clock = OlympiadEvening.AddSeconds(66);
        await bench.World.AdvanceOlympiadAsync(Ct);
        Assert.True(bench.World.InOlympiadArena(one.ObjectId));
        GrantReturn(one.Player);

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await bench.World.TrySkillUseAsync(one.Session, Return, 0, Ct));
    }

    [Fact]
    public async Task Return_relocate_clears_instance_id()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantReturn(player);
        PrepareElfWilderness(kit.World, session, player);
        int beforeX = player.X, beforeY = player.Y, beforeZ = player.Z;
        player.InstanceId = ZoneWorld.DuelInstanceBase + 42;

        Assert.Null(await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(session);

        Assert.Equal(0, player.InstanceId);
        Assert.NotEqual((beforeX, beforeY, beforeZ), (player.X, player.Y, player.Z));
        AssertOnElfWildernessReturnTown(player);
    }

    [Fact]
    public async Task Return_refuses_on_wyvern_rent_mount()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantReturn(player);
        player.Mount = new MountState
        {
            Kind = PetMountKind.Wyvern,
            NpcId = 12621,
            WyvernRent = true,
            RunSpeed = 170,
            WalkSpeed = 80
        };

        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Party_recall_solo_casts_with_caster_as_primary_target()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantPartyRecall(player);
        TeleportToWilderness(kit.World, session, player);
        int beforeX = player.X, beforeY = player.Y;

        Assert.Null(await kit.World.TrySkillUseAsync(session, PartyRecall, 0, CancellationToken.None));
        var cast = Assert.IsType<MagicSkillUseMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)))[1]);
        Assert.Equal(PartyRecall, cast.SkillId);
        Assert.Equal(player.ObjectId, cast.TargetObjectId);

        await kit.World.CompleteCastNowAsync(session);
        Assert.NotEqual((beforeX, beforeY), (player.X, player.Y));
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)));
    }

    [Fact]
    public async Task Party_recall_includes_mates_within_affect_range_only()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var leaderChar = kit.Create(18);
        var (leaderS, leader) = await kit.EnterAsync(leaderChar);
        var (nearS, near) = await kit.EnterAsync(kit.Create(18, x: leader.X + 500, y: leader.Y, z: leader.Z));
        var (farS, far) = await kit.EnterAsync(kit.Create(18, x: leader.X + 5_000, y: leader.Y, z: leader.Z));
        await FormPartyAsync(kit, leaderS, leader, nearS, near);
        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, far.ObjectId, 0, Ct));
        Assert.Null(await kit.World.TryPartyAnswerAsync(farS, leader.ObjectId, 1, Ct));
        GrantPartyRecall(leader);
        TeleportToWilderness(kit.World, leaderS, leader);
        TeleportToWilderness(kit.World, nearS, near, dx: 500);
        TeleportToWilderness(kit.World, farS, far, dx: 5_000);
        int leaderStartX = leader.X, leaderStartY = leader.Y;
        int nearStartX = near.X, nearStartY = near.Y;
        int farStartX = far.X, farStartY = far.Y;

        Assert.Null(await kit.World.TrySkillUseAsync(leaderS, PartyRecall, 0, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(leaderS);

        Assert.NotEqual((leaderStartX, leaderStartY), (leader.X, leader.Y));
        Assert.NotEqual((nearStartX, nearStartY), (near.X, near.Y));
        Assert.Equal((farStartX, farStartY), (far.X, far.Y));
        Assert.Equal(2, rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)).Count);
    }

    [Fact]
    public async Task Party_recall_still_teleports_caster_when_leader_mate_is_gone_at_hit_time()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var (leaderS, leader) = await kit.EnterAsync(kit.Create(18));
        var (mateS, mate) = await kit.EnterAsync(kit.Create(18, x: leader.X + 80, y: leader.Y, z: leader.Z));
        await FormPartyAsync(kit, leaderS, leader, mateS, mate);
        GrantPartyRecall(leader);
        TeleportToWilderness(kit.World, leaderS, leader);
        TeleportToWilderness(kit.World, mateS, mate, dx: 80);
        int leaderStartX = leader.X, leaderStartY = leader.Y;

        Assert.Null(await kit.World.TrySkillUseAsync(leaderS, PartyRecall, 0, CancellationToken.None));
        mate.Dead = true;
        await kit.World.CompleteCastNowAsync(leaderS);

        Assert.NotEqual((leaderStartX, leaderStartY), (leader.X, leader.Y));
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)));
    }

    [Fact]
    public async Task Skill_use_command_through_simulation_thread_teleports_on_complete_cast()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var (session, player) = await kit.EnterAsync(classId: 18);
        GrantReturn(player);
        PrepareElfWilderness(kit.World, session, player, rec);
        using var shutdown = new CancellationTokenSource();
        kit.World.StartSimulation(shutdown.Token);
        try
        {
            await Task.Delay(30);
            int beforeX = player.X, beforeY = player.Y, beforeZ = player.Z;

            var skillTask = kit.World.ExecuteAsync(session, new SkillUseCommand(Return, 0, CtrlPressed: false),
                CancellationToken.None);
            await Task.WhenAny(skillTask, Task.Delay(TimeSpan.FromMilliseconds(200)));
            Assert.Null(await skillTask);

            await SpinUntilAsync(() => player.PendingHit != null, TimeSpan.FromSeconds(5));
            await kit.World.CompleteCastNowAsync(session);

            Assert.NotEqual((beforeX, beforeY, beforeZ), (player.X, player.Y, player.Z));
            AssertOnElfWildernessReturnTown(player);
            Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTeleportToLocation)));
        }
        finally
        {
            await shutdown.CancelAsync();
        }
    }

    [Fact]
    public async Task Return_from_elf_wilderness_covers_every_schuttgart_normal_respawn()
    {
        var normals = ElfWildernessNormalRespawns();
        var seen = new HashSet<(int X, int Y, int Z)>();
        for (ulong seed = 0; seen.Count < normals.Length && seed < 2_000; seed++)
        {
            using var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, simulationSeed: seed);
            var (session, player) = await kit.EnterAsync(classId: 18);
            GrantReturn(player);
            PrepareElfWilderness(kit.World, session, player);
            Assert.Null(await kit.World.TrySkillUseAsync(session, Return, 0, CancellationToken.None));
            await kit.World.CompleteCastNowAsync(session);
            AssertOnElfWildernessReturnTown(player, normals);
            seen.Add((player.X, player.Y, player.Z));
        }

        Assert.Equal(normals.Length, seen.Count);
    }

    static async Task SpinUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
                return;
            await Task.Delay(10);
        }

        Assert.True(predicate(), "condition was not met before timeout");
    }
}
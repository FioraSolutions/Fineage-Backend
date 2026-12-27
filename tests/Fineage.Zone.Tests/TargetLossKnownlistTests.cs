using System.Reflection;
using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Interest;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>BE-10 (#1426): server target hygiene when the knownlist link breaks.</summary>
[Trait("Category", "Integration")]
public sealed class TargetLossKnownlistTests
{
    const int MobA = 9_510_101;
    const int MobB = 9_510_102;
    const int WindStrike = 1177;
    const int PowerStrike = 3;
    const int SummonKat = 1111;
    const int SquiresSword = 2369;
    const int AoiRange = 1_000;

    static SpawnCatalog TwoMobMap(int dx = 40) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["be10"] = new("be10", true,
            [
                new SpawnNpcDefinition(MobA, 900_510, "GremlinA", NetTestKit.ElfX + dx, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true),
                new SpawnNpcDefinition(MobB, 900_511, "GremlinB", NetTestKit.ElfX + dx + 40, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true),
            ])
        });

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> SetupAsync()
    {
        var aoi = new RangeAoi(AoiRange);
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, TwoMobMap(), "be10", aoi: aoi);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[WindStrike] = 1;
        player.KnownSkills[PowerStrike] = 1;
        player.CurMp = player.MaxMp = 5000;
        return (kit, session, player, rec);
    }

    /// <summary>Production NPC mover path: <see cref="ZoneWorld.TickNpcMovement"/> + <see cref="ZoneWorld.RefreshNpcWatchers"/>.</summary>
    static async Task NpcCompletesMoveLegAsync(NetTestKit kit, ZoneEntity npc, int destX, int destY)
    {
        npc.X = destX;
        npc.Y = destY;
        npc.MoveDestX = destX;
        npc.MoveDestY = destY;
        npc.MoveDestZ = npc.Z;
        kit.World.SetMoveActive(npc, true);
        npc.MoveLastTickMs = kit.Now.ToUnixTimeMilliseconds();
        kit.Now = kit.Now.AddMilliseconds(ZoneSimulationSettings.StepMilliseconds);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
    }

    static async Task WalkPlayerUntilKnownlistForgetsMobAsync(NetTestKit kit, ZoneEntity player, ZoneSession session, int mobId)
    {
        for (int i = 0; i < 4_000 && (player.MoveActive || session.SelectedTargetId == mobId); i++)
        {
            kit.Now = kit.Now.AddMilliseconds(ZoneSimulationSettings.StepMilliseconds);
            await kit.World.RunCombatTickAsync(CancellationToken.None);
            if (session.SelectedTargetId == 0)
                return;
        }
    }

    static int CallIndex(List<(string Method, object?[] Args)> calls, string method, int start = 0)
    {
        for (int i = start; i < calls.Count; i++)
        {
            if (calls[i].Method == method)
                return i;
        }
        return -1;
    }

    [Fact]
    public async Task Moving_away_from_selected_mob_clears_selection_and_refuses_skill_with_no_mp_spent()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));

        rec.Calls.Clear();
        int mpBefore = player.CurMp;
        long reuseBefore = player.SkillReuseUntilMs.GetValueOrDefault(WindStrike);
        int dist = AoiRange + RangeAoi.ForgetSlack + 2_000;
        Assert.Null(await kit.World.TryMoveAsync(session, mob.X - dist, mob.Y, mob.Z, CancellationToken.None));
        await WalkPlayerUntilKnownlistForgetsMobAsync(kit, player, session, MobA);

        Assert.Equal(0, session.SelectedTargetId);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));

        rec.Calls.Clear();
        Assert.Equal(SkillProtocol.Target, await kit.World.TrySkillUseAsync(session, WindStrike, 0, CancellationToken.None));
        Assert.Equal(mpBefore, player.CurMp);
        Assert.Equal(reuseBefore, player.SkillReuseUntilMs.GetValueOrDefault(WindStrike));
        Assert.Null(player.PendingHit);
    }

    [Fact]
    public async Task Mob_walking_away_while_player_stands_still_clears_selection()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        int dist = AoiRange + RangeAoi.ForgetSlack + 150;
        rec.Calls.Clear();
        await NpcCompletesMoveLegAsync(kit, mob, mob.X + dist, mob.Y);

        Assert.Equal(0, session.SelectedTargetId);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
        List<(string Method, object?[] Args)> calls;
        lock (rec.Calls)
            calls = [.. rec.Calls];
        int unselected = CallIndex(calls, nameof(IWorldEventPublisher.FanoutTargetUnselected));
        int diff = CallIndex(calls, nameof(IWorldEventPublisher.FanoutKnownlistDiff));
        Assert.True(unselected >= 0);
        Assert.True(diff >= 0);
        Assert.True(unselected < diff);
    }

    [Fact]
    public async Task Two_players_targeting_each_other_clear_both_selections_when_they_separate()
    {
        var (kit, sessionA, _, rec) = await SetupAsync();
        var (sessionB, playerB) = await kit.EnterAsync();
        Assert.Null(await kit.World.TrySelectTargetAsync(sessionA, playerB.ObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TrySelectTargetAsync(sessionB, sessionA.ObjectId, CancellationToken.None));
        rec.Calls.Clear();

        int dist = AoiRange + RangeAoi.ForgetSlack + 200;
        kit.World.TeleportPlayer(sessionA, playerB.X + dist, playerB.Y, playerB.Z);

        Assert.Equal(0, sessionA.SelectedTargetId);
        Assert.Equal(0, sessionB.SelectedTargetId);
        var unselected = rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected));
        Assert.Contains(unselected, a => SelfTargetUnselect(a, sessionA.ObjectId, playerB.ObjectId));
        Assert.Contains(unselected, a => SelfTargetUnselect(a, sessionB.ObjectId, sessionA.ObjectId));
        Assert.Equal(2, unselected.Count(a =>
            SelfTargetUnselect(a, sessionA.ObjectId, playerB.ObjectId) ||
            SelfTargetUnselect(a, sessionB.ObjectId, sessionA.ObjectId)));
    }

    static bool IsSelfTargetUnselect(object?[] args) =>
        args[0] is IReadOnlyList<int> watchers && watchers.Count == 1;

    static bool SelfTargetUnselect(object?[] args, int observerId, int lostTargetId) =>
        IsSelfTargetUnselect(args) && ((IReadOnlyList<int>)args[0]!)[0] == observerId && (int)args[1]! == lostTargetId;

    [Fact]
    public async Task Selected_B_attacking_lost_A_keeps_B_selected_but_stops_attack_on_A()
    {
        var (kit, session, player, _) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mobA));
        Assert.True(kit.World.TryGetEntityById(MobB, out _));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobB, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        session.SelectedTargetId = MobB;
        player.Intent.AutoAttackTargetId = MobA;

        await NpcCompletesMoveLegAsync(kit, mobA, mobA.X + AoiRange + RangeAoi.ForgetSlack + 100, mobA.Y);

        Assert.Equal(MobB, session.SelectedTargetId);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Selected_A_attacking_B_clears_selection_but_keeps_attacking_B()
    {
        var (kit, session, player, _) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mobA));
        Assert.True(kit.World.TryGetEntityById(MobB, out _));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobB, CancellationToken.None, forced: true));
        session.SelectedTargetId = MobA;
        player.Intent.AutoAttackTargetId = MobB;

        await NpcCompletesMoveLegAsync(kit, mobA, mobA.X + AoiRange + RangeAoi.ForgetSlack + 100, mobA.Y);

        Assert.Equal(0, session.SelectedTargetId);
        Assert.Equal(MobB, player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Cast_in_flight_survives_target_knownlist_loss()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, WindStrike, MobA, CancellationToken.None));
        long castEnd = player.CastingUntilMs;
        rec.Calls.Clear();

        int dist = AoiRange + RangeAoi.ForgetSlack + 80;
        await NpcCompletesMoveLegAsync(kit, mob, mob.X + dist, mob.Y);

        Assert.Equal(0, session.SelectedTargetId);
        Assert.NotNull(player.PendingHit);
        Assert.Equal(castEnd, player.CastingUntilMs);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillCanceled)));
    }

    [Fact]
    public async Task TargetUnselected_is_sent_once_before_entity_despawn_on_npc_despawn()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        rec.Calls.Clear();

        kit.World.DespawnNpcNow(mob.ObjectId);

        List<(string Method, object?[] Args)> calls;
        lock (rec.Calls)
            calls = [.. rec.Calls];
        int unselected = CallIndex(calls, nameof(IWorldEventPublisher.FanoutTargetUnselected));
        int despawn = CallIndex(calls, nameof(IWorldEventPublisher.FanoutEntityDespawn));
        Assert.True(unselected >= 0);
        Assert.True(despawn >= 0);
        Assert.True(unselected < despawn);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Selecting_B_after_A_drops_leaves_B_selected_and_notifies_client()
    {
        var nearBMap = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["be10"] = new("be10", true,
            [
                new SpawnNpcDefinition(MobA, 900_510, "GremlinA", NetTestKit.ElfX + 250, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true),
                new SpawnNpcDefinition(MobB, 900_511, "GremlinB", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true),
            ])
        });
        var aoi = new RangeAoi(AoiRange);
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, nearBMap, "be10", aoi: aoi);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.True(kit.World.TryGetEntityById(MobA, out var mobA));
        Assert.True(kit.World.TryGetEntityById(MobB, out _));
        Assert.Contains(MobB, player.Knownlist);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        int dist = AoiRange + RangeAoi.ForgetSlack + 90;
        Assert.Null(await kit.World.TryMoveAsync(session, mobA.X - dist, mobA.Y, mobA.Z, CancellationToken.None));
        await WalkPlayerUntilKnownlistForgetsMobAsync(kit, player, session, MobA);
        Assert.Equal(0, session.SelectedTargetId);
        Assert.Contains(MobB, player.Knownlist);
        Assert.DoesNotContain(MobA, player.Knownlist);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobB, CancellationToken.None));
        Assert.Equal(MobB, session.SelectedTargetId);
        var unselected = rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected));
        Assert.Empty(unselected);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)));
    }

    [Fact]
    public async Task Self_target_is_never_cleared_by_forget()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.Null(await kit.World.TrySelectTargetAsync(session, session.ObjectId, CancellationToken.None));
        rec.Calls.Clear();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        int dist = AoiRange + RangeAoi.ForgetSlack + 120;
        Assert.Null(await kit.World.TryMoveAsync(session, mob.X - dist, mob.Y, mob.Z, CancellationToken.None));
        await WalkPlayerUntilKnownlistForgetsMobAsync(kit, player, session, MobA);
        Assert.DoesNotContain(MobA, player.Knownlist);
        Assert.Equal(session.ObjectId, session.SelectedTargetId);
        Assert.DoesNotContain(session.ObjectId, rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected))
            .Select(a => a[1]).OfType<int>());
    }

    [Fact]
    public async Task Own_servitor_selection_cleared_after_owner_teleport_mobius_setTarget_null()
    {
        var (kit, session, player, rec) = await SetupAsync();
        player.KnownSkills[SummonKat] = 1;
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, kat.ObjectId, CancellationToken.None));
        rec.Calls.Clear();
        kit.World.TeleportPlayer(session, player.X + 500, player.Y + 500, player.Z);
        Assert.Equal(0, session.SelectedTargetId);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Own_servitor_dismiss_clears_owner_selection()
    {
        var (kit, session, player, rec) = await SetupAsync();
        player.KnownSkills[SummonKat] = 1;
        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, kat.ObjectId, CancellationToken.None));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySummonCommandAsync(session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.Unsummon }, CancellationToken.None));

        Assert.Equal(0, session.SelectedTargetId);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Teleport_clears_auto_attack_and_pending_cast_on_previous_target()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        player.Intent.PendingCastSkillId = WindStrike;
        player.Intent.PendingCastTargetId = MobA;
        player.Intent.PendingCastAtUnixMs = 9_999_999_999_000L;
        rec.Calls.Clear();

        kit.World.TeleportPlayer(session, mob.X - 400, mob.Y, mob.Z);

        Assert.Equal(0, session.SelectedTargetId);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Equal(0, player.Intent.PendingCastSkillId);
        Assert.Equal(0, player.Intent.PendingCastTargetId);
    }

    [Fact]
    public async Task Far_party_member_stays_selected_when_never_in_knownlist()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, TwoMobMap(), "be10", aoi: new RangeAoi(AoiRange));
        var (session, player) = await kit.EnterAsync();
        var (_, mate) = await kit.EnterAsync(x: player.X + 50_000, y: player.Y, z: player.Z);
        kit.World.FormQuestParty(player, mate);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.DoesNotContain(mate.ObjectId, player.Knownlist);
        session.SelectedTargetId = mate.ObjectId;
        rec.Calls.Clear();
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 200, player.Y, player.Z, CancellationToken.None));
        Assert.Equal(mate.ObjectId, session.SelectedTargetId);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Far_party_member_loses_selection_when_mate_logs_out()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, TwoMobMap(), "be10", aoi: new RangeAoi(AoiRange));
        var (sessionNear, playerNear) = await kit.EnterAsync();
        var (sessionFar, mateFar) = await kit.EnterAsync(x: playerNear.X + 50_000, y: playerNear.Y, z: playerNear.Z);
        kit.World.FormQuestParty(playerNear, mateFar);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        sessionNear.SelectedTargetId = mateFar.ObjectId;
        rec.Calls.Clear();

        await kit.World.LeaveAsync(sessionFar, CancellationToken.None);

        Assert.Equal(0, sessionNear.SelectedTargetId);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
    }

    [Fact]
    public async Task Skill_with_zero_target_after_teleport_does_not_use_previous_selection()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        rec.Calls.Clear();
        kit.World.TeleportPlayer(session, mob.X - 200, mob.Y, mob.Z);
        Assert.Equal(0, session.SelectedTargetId);
        int mp = player.CurMp;
        Assert.Equal(SkillProtocol.Target, await kit.World.TrySkillUseAsync(session, WindStrike, 0, CancellationToken.None));
        Assert.Equal(mp, player.CurMp);
    }

    [Fact]
    public async Task Dead_mob_nearby_stays_selected_until_player_walks_out_of_corpse_knownlist()
    {
        var (kit, session, player, rec) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        kit.World.ApplyNpcDamageOnStep(player, mob, mob.MaxHp);
        Assert.True(mob.Dead);
        Assert.Equal(MobA, session.SelectedTargetId);

        int dist = AoiRange + RangeAoi.ForgetSlack + 150;
        Assert.Null(await kit.World.TryMoveAsync(session, mob.X - dist, mob.Y, mob.Z, CancellationToken.None));
        await WalkPlayerUntilKnownlistForgetsMobAsync(kit, player, session, MobA);

        Assert.Equal(0, session.SelectedTargetId);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)));
        int mp = player.CurMp;
        Assert.Equal(SkillProtocol.Target, await kit.World.TrySkillUseAsync(session, WindStrike, 0, CancellationToken.None));
        Assert.Equal(mp, player.CurMp);
    }

    [Fact]
    public async Task Pending_in_range_cast_is_cancelled_when_target_leaves_knownlist()
    {
        var (kit, session, player, _) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        player.Intent.PendingCastSkillId = WindStrike;
        player.Intent.PendingCastTargetId = MobA;
        player.Intent.PendingCastAtUnixMs = 9_999_999_999_000L;

        await NpcCompletesMoveLegAsync(kit, mob, mob.X + AoiRange + RangeAoi.ForgetSlack + 100, mob.Y);

        Assert.Equal(0, player.Intent.PendingCastSkillId);
        Assert.Equal(0, player.Intent.PendingCastTargetId);
    }

    [Fact]
    public async Task Logging_out_does_not_send_TargetUnselected_to_closing_session()
    {
        var (kit, sessionA, _, rec) = await SetupAsync();
        var (sessionB, playerB) = await kit.EnterAsync();
        Assert.Null(await kit.World.TrySelectTargetAsync(sessionB, sessionA.ObjectId, CancellationToken.None));
        rec.Calls.Clear();

        await kit.World.LeaveAsync(sessionA, CancellationToken.None);

        var selfFanouts = rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected))
            .Where(a => a[0] is IReadOnlyList<int> w && w.Count == 1 && w[0] == sessionA.ObjectId)
            .ToList();
        Assert.Empty(selfFanouts);
        Assert.Equal(0, sessionB.SelectedTargetId);
    }

    [Fact]
    public async Task Forget_slack_band_still_allows_combat_while_mob_stays_in_knownlist()
    {
        var aoi = new RangeAoi(AoiRange);
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, TwoMobMap(), "be10", aoi: aoi);
        var (session, player) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        int dist = AoiRange + RangeAoi.ForgetSlack - 50;
        Assert.Null(await kit.World.TryMoveAsync(session, mob.X - dist, player.Y, player.Z, CancellationToken.None));
        Assert.False(aoi.CanSee(player.ObjectId, mob.ObjectId));
        Assert.Contains(mob.ObjectId, player.Knownlist);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        Assert.Equal(MobA, session.SelectedTargetId);
    }

    [Fact]
    public async Task Chasing_mob_leaves_knownlist_and_reenters_without_stale_combat_pin()
    {
        var (kit, session, player, _) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        mob.AggroTargetId = player.ObjectId;
        int far = AoiRange + RangeAoi.ForgetSlack + 100;
        await NpcCompletesMoveLegAsync(kit, mob, mob.X + far, mob.Y);
        Assert.Equal(0, session.SelectedTargetId);
        Assert.DoesNotContain(MobA, player.Knownlist);

        await NpcCompletesMoveLegAsync(kit, mob, NetTestKit.ElfX + 40, NetTestKit.ElfY);
        Assert.Contains(MobA, player.Knownlist);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Equal(MobA, session.SelectedTargetId);
    }

    [Fact]
    public async Task Relocate_with_instance_change_resets_split_selection_attack_and_cast()
    {
        var (kit, session, player, _) = await SetupAsync();
        Assert.True(kit.World.TryGetEntityById(MobA, out var mobA));
        Assert.True(kit.World.TryGetEntityById(MobB, out _));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobB, CancellationToken.None, forced: true));
        Assert.Null(await kit.World.TrySkillUseAsync(session, WindStrike, MobA, CancellationToken.None));
        Assert.True(player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds());

        var relocate = typeof(ZoneWorld).GetMethod("Relocate", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(relocate);
        int newInstance = player.InstanceId == 0 ? 7 : 0;
        relocate.Invoke(kit.World, [player, mobA.X - 300, mobA.Y, mobA.Z, (int?)newInstance, true, null, false]);

        Assert.Equal(newInstance, player.InstanceId);
        Assert.Equal(0, session.SelectedTargetId);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Null(player.PendingHit);
        Assert.Equal(0, player.Intent.PendingCastSkillId);
    }
}
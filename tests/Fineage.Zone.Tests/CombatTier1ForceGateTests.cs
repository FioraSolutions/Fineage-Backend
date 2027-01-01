using Fineage.Accounts;
using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Tier-1 combat force gate (#1503, BE-3 / CL-2 follow-up): plain <c>AttackRequest</c> (<c>forced=false</c>) versus
/// Ctrl, across clan war, duel, arena, and forced auto-attack continuation. Tests the shared
/// <see cref="ZoneWorld.PlayerAutoAttackable"/> / <see cref="ZoneWorld.NeedsForce"/> pipeline — not per-context hacks.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CombatTier1ForceGateTests
{
    const int SquiresSword = 2369;
    // Outside every peace polygon (same tile pairing as <see cref="NetPvpTests.SetupAsync"/>).
    const int FieldX = 0, FieldY = 0, FieldZ = 0;
    const int ArenaX = -87_920, ArenaY = 142_220, ArenaZ = -2_000;
    const int DuelX = 46_045, DuelY = 41_251, DuelZ = -3_440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static SpawnCatalog OpenFieldMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["tier1"] = new("tier1", true, [])
        });

    static async Task<NetTestKit> KitAsync() =>
        new(loadTestCombat: LoadTestCombatSettings.Disabled, OpenFieldMap(), "tier1", geo: GeoEngine.Empty, combatRandom: new AlwaysLandCombatRandom());

    static void PlaceField(NetTestKit kit, ZoneSession a, ZoneEntity aE, ZoneSession b, ZoneEntity bE, int gap = 40)
    {
        aE.X = a.X = FieldX;
        aE.Y = a.Y = FieldY;
        aE.Z = a.Z = FieldZ;
        bE.X = b.X = FieldX + gap;
        bE.Y = b.Y = FieldY;
        bE.Z = b.Z = FieldZ;
        aE.MaxHp = aE.CurHp = 100_000;
        bE.MaxHp = bE.CurHp = 100_000;
        kit.World.MoveAoiNow(aE.ObjectId, aE.X, aE.Y);
        kit.World.MoveAoiNow(bE.ObjectId, bE.X, bE.Y);
        Assert.Contains(bE.ObjectId, aE.Knownlist);
        Assert.Contains(aE.ObjectId, bE.Knownlist);
    }

    static void Arm(ZoneEntity player) =>
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));

    /// <summary>Mobius AttackRequest select-then-attack with an explicit <c>forced</c> flag on every packet.</summary>
    static async Task RequestAttackAsync(NetTestKit kit, ZoneSession session, ZoneEntity attacker, int targetId, bool forced)
    {
        if (session.SelectedTargetId != targetId)
            Assert.Null(await kit.World.TrySelectTargetAsync(session, targetId, Ct));
        Assert.Null(await kit.World.TryAttackAsync(session, targetId, Ct, forced: forced));
    }

    static async Task AdvanceSwingsAsync(NetTestKit kit, int count)
    {
        for (int i = 0; i < count; i++)
        {
            kit.Now = kit.Now.AddMilliseconds(3_000);
            await kit.World.RunPlayerCombatTickAsync(Ct);
        }
    }

    static async Task<(NetTestKit Kit, ZoneSession AS, ZoneEntity AE, ZoneSession BS, ZoneEntity BE)> FieldPairAsync()
    {
        var (kit, aS, aE, bS, bE, _) = await NetPvpTests.SetupAsync();
        aE.MaxHp = aE.CurHp = bE.MaxHp = bE.CurHp = 100_000;
        return (kit, aS, aE, bS, bE);
    }

    static async Task<(ZoneSession, ZoneEntity)> EnterFieldAsync(NetTestKit kit, int dx = 0)
    {
        var (s, e) = await kit.EnterAsync(classId: HumanClasses.Fighter, level: 40, x: FieldX + dx, y: FieldY, z: FieldZ);
        Arm(e);
        return (s, e);
    }

    sealed record ClanMember(int ClanId, ZoneSession Leader, ZoneEntity LeaderE);

    static async Task<ClanMember> ClanAsync(NetTestKit kit, string name, int minMembers = 15)
    {
        var (leader, leaderE) = await EnterFieldAsync(kit);
        Assert.Null(await kit.World.TryClanCreateAsync(leader, new ClanCreateRequestMsg { Name = name }, kit.Now, Ct));
        int clanId = leaderE.ClanId;
        Assert.True(kit.World.SetClanLevel(clanId, 5));
        for (int i = 0; i < minMembers - 1; i++)
        {
            var (m, me) = await EnterFieldAsync(kit, dx: 200 + i * 5);
            Assert.Null(await kit.World.TryClanInviteAsync(leader,
                new ClanInviteRequestMsg { TargetObjectId = me.ObjectId }, kit.Now, Ct));
            Assert.Null(await kit.World.TryClanAnswerAsync(m,
                new ClanAnswerJoinRequestMsg { RequestorObjectId = leaderE.ObjectId, Response = 1 }, kit.Now, Ct));
        }
        return new ClanMember(clanId, leader, leaderE);
    }

    static (WorldBench Bench, MutableClock Clock) DuelBench()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty,
            combatRandom: new AlwaysLandCombatRandom());
        return (bench, clock);
    }

    static async Task<BenchPlayer> DuelFighterAsync(WorldBench bench, string name, int dx = 0, int dy = 0)
    {
        var p = await bench.EnterAsync(name.ToLowerInvariant(), name, [new StoredItem(57, 1000, -1)], level: 60,
            x: DuelX + dx, y: DuelY + dy, z: DuelZ, clearRecorder: false);
        p.Player.CurHp = p.Player.MaxHp = 3_000;
        Arm(p.Player);
        return p;
    }

    static void AdvanceDuel(WorldBench bench, MutableClock clock, int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            clock.Now = clock.Now.AddSeconds(1);
            bench.World.AdvanceDuels();
        }
    }

    static async Task<(BenchPlayer A, BenchPlayer B)> StartDuelPairAsync(WorldBench bench, MutableClock clock)
    {
        var a = await DuelFighterAsync(bench, "DuelA");
        var b = await DuelFighterAsync(bench, "DuelB", dx: 80);
        Assert.Null(await bench.World.TryDuelCommandAsync(a.Session, new DuelCommandNetMsg { Kind = DuelCommandKind.Request, TargetName = b.Player.Name }, Ct));
        Assert.Null(await bench.World.TryDuelCommandAsync(b.Session, new DuelCommandNetMsg { Kind = DuelCommandKind.Answer, Response = 1 }, Ct));
        AdvanceDuel(bench, clock, 3 + 1 + 4);
        Assert.Equal(DuelFighterState.Duelling, a.Player.DuelState);
        Assert.True(bench.World.IsPlayerAutoAttackable(a.Player, b.Player));
        return (a, b);
    }

    static async Task RequestAttackAsync(WorldBench bench, BenchPlayer attacker, int targetId, bool forced)
    {
        if (attacker.Session.SelectedTargetId != targetId)
            Assert.Null(await bench.World.TrySelectTargetAsync(attacker.Session, targetId, Ct));
        Assert.Null(await bench.World.TryAttackAsync(attacker.Session, targetId, Ct, forced: forced));
    }

    static async Task AdvanceSwingsAsync(WorldBench bench, MutableClock clock, int count)
    {
        for (int i = 0; i < count; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(3_000);
            await bench.World.RunPlayerCombatTickAsync(Ct);
        }
    }

    static async Task AssertPlainRefusedAsync(NetTestKit kit, ZoneSession atk, ZoneEntity attacker, ZoneEntity victim)
    {
        int hp = victim.CurHp;
        await RequestAttackAsync(kit, atk, attacker, victim.ObjectId, forced: false);
        await AdvanceSwingsAsync(kit, 3);
        Assert.Equal(0, attacker.Intent.AutoAttackTargetId);
        Assert.Equal(hp, victim.CurHp);
    }

    static async Task AssertPlainAllowedAsync(NetTestKit kit, ZoneSession atk, ZoneEntity attacker, ZoneEntity victim)
    {
        Assert.True(kit.World.IsPlayerAutoAttackable(attacker, victim));
        int hp = victim.CurHp;
        await RequestAttackAsync(kit, atk, attacker, victim.ObjectId, forced: false);
        Assert.Equal(victim.ObjectId, attacker.Intent.AutoAttackTargetId);
        Assert.False(attacker.Intent.AutoAttackForced);
        await AdvanceSwingsAsync(kit, 4);
        Assert.True(victim.CurHp < hp, $"expected damage; HP stayed {victim.CurHp}");
    }

    [Fact]
    public async Task Mutual_clan_war_allows_plain_attack_without_ctrl()
    {
        var (kit, aS, aE, bS, bE) = await FieldPairAsync();
        aE.Level = bE.Level = 40;
        aE.Exp = bE.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(40);
        Assert.Null(await kit.World.TryClanCreateAsync(aS, new ClanCreateRequestMsg { Name = "TierAlpha" }, kit.Now, Ct));
        Assert.Null(await kit.World.TryClanCreateAsync(bS, new ClanCreateRequestMsg { Name = "TierBeta" }, kit.Now, Ct));
        Assert.True(kit.World.SetClanLevel(aE.ClanId, 5));
        Assert.True(kit.World.SetClanLevel(bE.ClanId, 5));
        Assert.True(kit.World.SetMutualWar(aE.ClanId, bE.ClanId));
        await AssertPlainAllowedAsync(kit, aS, aE, bE);
    }

    [Fact]
    public async Task Duel_opponent_allows_plain_attack_without_ctrl()
    {
        var (bench, clock) = DuelBench();
        var (a, b) = await StartDuelPairAsync(bench, clock);
        int hp = b.Player.CurHp;
        await RequestAttackAsync(bench, a, b.ObjectId, forced: false);
        Assert.Equal(b.ObjectId, a.Player.Intent.AutoAttackTargetId);
        Assert.False(a.Player.Intent.AutoAttackForced);
        for (int i = 0; i < 24 && b.Player.CurHp >= hp; i++)
            await AdvanceSwingsAsync(bench, clock, 1);
        Assert.True(b.Player.CurHp < hp);
    }

    [Fact]
    public async Task Two_players_both_in_arena_allow_plain_attack_without_ctrl()
    {
        var kit = await KitAsync();
        var (aS, aE) = await kit.EnterAsync(classId: HumanClasses.Fighter, level: 40, x: ArenaX, y: ArenaY, z: ArenaZ);
        var (bS, bE) = await kit.EnterAsync(classId: HumanClasses.Fighter, level: 40, x: ArenaX + 40, y: ArenaY, z: ArenaZ);
        aE.MaxHp = aE.CurHp = bE.MaxHp = bE.CurHp = 100_000;
        kit.World.MoveAoiNow(aE.ObjectId, aE.X, aE.Y);
        kit.World.MoveAoiNow(bE.ObjectId, bE.X, bE.Y);
        Assert.Contains(bE.ObjectId, aE.Knownlist);
        Assert.True(kit.World.InPvpArea(aE));
        Assert.True(kit.World.IsPlayerAutoAttackable(aE, bE));
        int hp = bE.CurHp;
        await RequestAttackAsync(kit, aS, aE, bE.ObjectId, forced: false);
        Assert.Equal(bE.ObjectId, aE.Intent.AutoAttackTargetId);
        await NetPvpTests.SwingUntilAsync(kit, aS, bE.ObjectId, () => bE.CurHp < hp);
    }

    [Fact]
    public async Task One_sided_clan_war_refuses_plain_attack_without_ctrl()
    {
        var kit = await KitAsync();
        var alpha = await ClanAsync(kit, "OneSideA");
        var beta = await ClanAsync(kit, "OneSideB");
        var (aS, aE) = (alpha.Leader, alpha.LeaderE);
        var (bS, bE) = (beta.Leader, beta.LeaderE);
        Assert.Null(await kit.World.TryPledgeCommandAsync(aS,
            NetCodec.DecodePledgeCommand(NetCodec.EncodePledgeCommand(
                new PledgeCommandNetMsg { Kind = PledgeCommandKind.DeclareWar, Name = "OneSideB" })),
            kit.Now, Ct));
        PlaceField(kit, aS, aE, bS, bE);
        Assert.False(kit.World.IsPlayerAutoAttackable(aE, bE));
        await AssertPlainRefusedAsync(kit, aS, aE, bE);
    }

    [Fact]
    public async Task Mutual_war_academy_member_refuses_plain_attack_without_ctrl()
    {
        var kit = await KitAsync();
        var alpha = await ClanAsync(kit, "AcadWarA");
        var beta = await ClanAsync(kit, "AcadWarB");
        Assert.True(kit.World.SetMutualWar(alpha.ClanId, beta.ClanId));
        Assert.Null(kit.World.CreateSubUnit(beta.Leader, "Pupils", "", PledgeProtocol.Academy));
        var (pupil, pupilE) = await EnterFieldAsync(kit, dx: 50);
        Assert.Null(await kit.World.TryClanInviteAsync(beta.Leader,
            new ClanInviteRequestMsg { TargetObjectId = pupilE.ObjectId, PledgeType = PledgeProtocol.Academy }, kit.Now, Ct));
        Assert.Null(await kit.World.TryClanAnswerAsync(pupil,
            new ClanAnswerJoinRequestMsg { RequestorObjectId = beta.LeaderE.ObjectId, Response = 1 }, kit.Now, Ct));
        PlaceField(kit, alpha.Leader, alpha.LeaderE, pupil, pupilE);
        Assert.False(kit.World.IsPlayerAutoAttackable(alpha.LeaderE, pupilE));
        await AssertPlainRefusedAsync(kit, alpha.Leader, alpha.LeaderE, pupilE);
    }

    [Fact]
    public async Task Party_mates_refuse_plain_attack_without_ctrl_even_when_flagged()
    {
        var (kit, aS, aE, bS, bE) = await FieldPairAsync();
        kit.World.FormQuestParty(aE, bE);
        bE.PvpFlagged = true;
        Assert.False(kit.World.IsPlayerAutoAttackable(aE, bE));
        await AssertPlainRefusedAsync(kit, aS, aE, bE);
    }

    [Fact]
    public async Task Outsider_next_to_a_duel_refuses_plain_attack_on_a_fighter()
    {
        var (bench, clock) = DuelBench();
        var (a, b) = await StartDuelPairAsync(bench, clock);
        var c = await DuelFighterAsync(bench, "Outsider", dx: 10);
        Assert.False(bench.World.IsPlayerAutoAttackable(c.Player, a.Player));
        int hp = a.Player.CurHp;
        await RequestAttackAsync(bench, c, a.ObjectId, forced: false);
        await AdvanceSwingsAsync(bench, clock, 3);
        Assert.Equal(0, c.Player.Intent.AutoAttackTargetId);
        Assert.Equal(hp, a.Player.CurHp);
    }

    [Fact]
    public async Task Arena_versus_field_refuses_plain_attack_when_only_one_is_inside()
    {
        var kit = await KitAsync();
        var (aS, aE) = await kit.EnterAsync(classId: HumanClasses.Fighter, level: 40, x: ArenaX, y: ArenaY, z: ArenaZ);
        var (bS, bE) = await EnterFieldAsync(kit, dx: 40);
        Arm(aE);
        aE.MaxHp = aE.CurHp = bE.MaxHp = bE.CurHp = 100_000;
        Assert.True(kit.World.InPvpArea(aE));
        Assert.False(kit.World.InPvpArea(bE));
        Assert.False(kit.World.IsPlayerAutoAttackable(aE, bE));
        await AssertPlainRefusedAsync(kit, aS, aE, bE);
    }

    [Fact]
    public async Task Normal_white_player_refuses_plain_attack_without_ctrl()
    {
        var (kit, aS, aE, bS, bE) = await FieldPairAsync();
        Assert.False(kit.World.IsPlayerAutoAttackable(aE, bE));
        await AssertPlainRefusedAsync(kit, aS, aE, bE);
    }

    [Fact]
    public async Task Plain_click_during_forced_auto_attack_keeps_forced_and_keeps_swinging()
    {
        var (kit, aS, aE, bS, bE) = await FieldPairAsync();
        await RequestAttackAsync(kit, aS, aE, bE.ObjectId, forced: true);
        Assert.True(aE.Intent.AutoAttackForced);
        Assert.Equal(bE.ObjectId, aE.Intent.AutoAttackTargetId);
        await NetPvpTests.SwingUntilAsync(kit, aS, bE.ObjectId, () => bE.CurHp < 100_000);
        int hpAfterFirst = bE.CurHp;

        Assert.Null(await kit.World.TryAttackAsync(aS, bE.ObjectId, Ct, forced: false));
        Assert.True(aE.Intent.AutoAttackForced, "plain re-click must not clear Forced on a running Ctrl attack");
        Assert.Equal(bE.ObjectId, aE.Intent.AutoAttackTargetId);

        await AdvanceSwingsAsync(kit, 3);
        Assert.Equal(bE.ObjectId, aE.Intent.AutoAttackTargetId);
        Assert.True(aE.Intent.AutoAttackForced);
        Assert.True(bE.CurHp < hpAfterFirst, "forced auto-attack must keep swinging after a plain click");
    }

    [Fact]
    public async Task Plain_click_after_cancelled_forced_attack_does_not_restart_on_white()
    {
        var (kit, aS, aE, bS, bE) = await FieldPairAsync();
        await RequestAttackAsync(kit, aS, aE, bE.ObjectId, forced: true);
        Assert.True(aE.Intent.AutoAttackForced);
        Assert.Null(await kit.World.TryCancelTargetAsync(aS, unselect: true, Ct));
        Assert.False(aE.Intent.AutoAttackForced);
        Assert.Equal(0, aE.Intent.AutoAttackTargetId);
        int hp = bE.CurHp;
        await RequestAttackAsync(kit, aS, aE, bE.ObjectId, forced: false);
        await AdvanceSwingsAsync(kit, 3);
        Assert.Equal(0, aE.Intent.AutoAttackTargetId);
        Assert.Equal(hp, bE.CurHp);
    }
}

/// <summary>Real <see cref="NetOpcode.AttackRequest"/> wire path with explicit <c>Forced = false</c> on every packet.</summary>
[Trait("Category", "Integration")]
[Collection(nameof(NetLoopbackWireCollection))]
public sealed class CombatTier1ForceGateWireTests
{
    const int FieldX = 49_000, FieldY = 50_000, FieldZ = -3_000;
    static CancellationToken Ct => CancellationToken.None;

    static Task SendAttackAsync(NetMoveVisibilityRig.Player who, NetMoveVisibilityRig.Player target, bool forced) =>
        who.Net.SendAsync(NetOpcode.AttackRequest,
            NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = target.ObjectId, Forced = forced }), Ct);

    static async Task WireAttackAsync(NetMoveVisibilityRig.Player who, NetMoveVisibilityRig.Player target, bool forced)
    {
        await SendAttackAsync(who, target, forced);
        await who.DrainAsync();
        await SendAttackAsync(who, target, forced);
        await who.DrainAsync();
    }

    static async Task<int> ClanAsync(NetMoveVisibilityRig rig, NetMoveVisibilityRig.Player p, string name)
    {
        p.Entity.Level = 40;
        Assert.Null(await rig.World.ExecuteAsync(p.Entity.Session!, new ClanCreateCommand(new ClanCreateRequestMsg { Name = name }), rig.Ct));
        return p.Entity.ClanId;
    }

    [Fact]
    public async Task Wire_mutual_war_plain_explicit_forced_false_hits()
    {
        await using var rig = await NetMoveVisibilityRig.StartAsync(Ct, combatRandom: new AlwaysLandCombatRandom());
        var a = await rig.JoinAsync(FieldX, FieldY, FieldZ);
        var b = await rig.JoinAsync(FieldX + 30, FieldY, FieldZ);
        a.Entity.Level = b.Entity.Level = 40;
        b.Entity.MaxHp = b.Entity.CurHp = 100_000;
        int ca = await ClanAsync(rig, a, "WireA");
        int cb = await ClanAsync(rig, b, "WireB");
        Assert.True(rig.World.SetClanLevel(ca, 5));
        Assert.True(rig.World.SetClanLevel(cb, 5));
        Assert.True(rig.World.SetMutualWar(ca, cb));
        Assert.True(rig.World.IsPlayerAutoAttackable(a.Entity, b.Entity));
        int hp = b.Entity.CurHp;
        await WireAttackAsync(a, b, forced: false);
        for (int i = 0; i < 40 && b.Entity.CurHp >= hp; i++)
            await rig.AdvanceAsync(500);
        Assert.Equal(b.ObjectId, a.Entity.Intent.AutoAttackTargetId);
        Assert.False(a.Entity.Intent.AutoAttackForced);
        Assert.True(b.Entity.CurHp < hp);
    }

    [Fact]
    public async Task Wire_white_plain_explicit_forced_false_does_not_hit()
    {
        await using var rig = await NetMoveVisibilityRig.StartAsync(Ct, combatRandom: new AlwaysLandCombatRandom());
        var a = await rig.JoinAsync(FieldX, FieldY, FieldZ);
        var b = await rig.JoinAsync(FieldX + 30, FieldY, FieldZ);
        b.Entity.MaxHp = b.Entity.CurHp = 100_000;
        await WireAttackAsync(a, b, forced: false);
        await rig.AdvanceAsync(4_000);
        Assert.Equal(0, a.Entity.Intent.AutoAttackTargetId);
        Assert.Equal(100_000, b.Entity.CurHp);
    }

    [Fact]
    public async Task Wire_forced_then_plain_explicit_forced_false_keeps_swinging()
    {
        await using var rig = await NetMoveVisibilityRig.StartAsync(Ct, combatRandom: new AlwaysLandCombatRandom());
        var a = await rig.JoinAsync(FieldX, FieldY, FieldZ);
        var b = await rig.JoinAsync(FieldX + 30, FieldY, FieldZ);
        b.Entity.MaxHp = b.Entity.CurHp = 100_000;
        await WireAttackAsync(a, b, forced: true);
        Assert.True(a.Entity.Intent.AutoAttackForced);
        await rig.AdvanceAsync(3_000);
        int hpMid = b.Entity.CurHp;
        await SendAttackAsync(a, b, forced: false);
        await a.DrainAsync();
        Assert.True(a.Entity.Intent.AutoAttackForced);
        await rig.AdvanceAsync(9_000);
        Assert.Equal(b.ObjectId, a.Entity.Intent.AutoAttackTargetId);
        Assert.True(b.Entity.CurHp < hpMid);
    }
}
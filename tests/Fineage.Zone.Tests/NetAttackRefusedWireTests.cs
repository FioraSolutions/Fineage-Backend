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
/// Authoritative <see cref="NetOpcode.AttackRefused"/> on the loopback Net path (Refs FioraSolutions/Fineage#2990).
/// </summary>
[Trait("Category", "Integration")]
[Collection(nameof(NetLoopbackWireCollection))]
public sealed class NetAttackRefusedWireTests
{
    const int MobId = 9_500_101;
    const int PowerStrike = 3;
    const int SquiresSword = 2369;
    const int SummonKat = 1111;
    const int FieldX = 0, FieldY = 0, FieldZ = 0;

    static CancellationToken Ct => CancellationToken.None;

    static SpawnCatalog MobMap(int x, int y, int z) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["ar"] = new("ar", true,
            [
                new SpawnNpcDefinition(MobId, 900_501, "Gremlin", x + 60, y, z, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<List<PacketEnvelope>> SendAttackAsync(NetMoveVisibilityRig.Player who, int targetId, bool forced, bool selectFirst = true)
    {
        if (selectFirst && who.Entity.Session!.SelectedTargetId != targetId)
        {
            await who.Net.SendAsync(NetOpcode.AttackRequest,
                NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = targetId, Forced = true }), Ct);
            await who.DrainAsync();
        }

        await who.Net.SendAsync(NetOpcode.AttackRequest,
            NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = targetId, Forced = forced }), Ct);
        return await who.DrainAsync();
    }

    static async Task<int> ClanAsync(NetMoveVisibilityRig rig, NetMoveVisibilityRig.Player p, string name)
    {
        p.Entity.Level = 10;
        Assert.Null(await rig.World.ExecuteAsync(p.Entity.Session!, new ClanCreateCommand(new ClanCreateRequestMsg { Name = name }), Ct));
        return p.Entity.ClanId;
    }

    static async Task InviteAndJoinAsync(NetMoveVisibilityRig rig, NetMoveVisibilityRig.Player leader, NetMoveVisibilityRig.Player member)
    {
        Assert.Null(await rig.World.ExecuteAsync(leader.Entity.Session!,
            new ClanInviteCommand(new ClanInviteRequestMsg { TargetObjectId = member.ObjectId }), Ct));
        Assert.Null(await rig.World.ExecuteAsync(member.Entity.Session!,
            new ClanAnswerCommand(new ClanAnswerJoinRequestMsg { RequestorObjectId = leader.ObjectId, Response = 1 }), Ct));
    }

    static List<AttackRefusedNetMsg> RefusedOf(IEnumerable<PacketEnvelope> frames) =>
        frames.Where(f => f.Opcode == NetOpcode.AttackRefused)
            .Select(f => NetCodec.DecodeAttackRefused(f.Payload))
            .ToList();

    static AttackRefusedNetMsg AssertSingleRefused(IEnumerable<PacketEnvelope> frames, int targetId)
    {
        var list = RefusedOf(frames);
        var msg = Assert.Single(list);
        Assert.Equal(targetId, msg.TargetObjectId);
        return msg;
    }

    static async Task<(NetMoveVisibilityRig Rig, NetMoveVisibilityRig.Player A, NetMoveVisibilityRig.Player B,
        NetMoveVisibilityRig.Player W)> FieldTrioAsync(SpawnCatalog? map = null)
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct, map ?? MobMap(FieldX, FieldY, FieldZ), "ar", combatRandom: new AlwaysLandCombatRandom());
        var a = await rig.JoinAsync(FieldX, FieldY, FieldZ);
        var b = await rig.JoinAsync(FieldX + 35, FieldY, FieldZ);
        var w = await rig.JoinAsync(FieldX + 400, FieldY, FieldZ);
        a.Entity.MaxHp = a.Entity.CurHp = b.Entity.MaxHp = b.Entity.CurHp = 100_000;
        b.Entity.Inventory!.Equip(b.Entity.Inventory.Add(SquiresSword));
        a.Entity.Inventory!.Equip(a.Entity.Inventory.Add(SquiresSword));
        await a.DrainAsync();
        await b.DrainAsync();
        await w.DrainAsync();
        return (rig, a, b, w);
    }

    [Fact]
    public async Task Plain_click_on_white_player_emits_one_refusal_with_attack_inactive()
    {
        var (rig, a, b, w) = await FieldTrioAsync();
        await using var _ = rig;

        var frames = await SendAttackAsync(a, b.ObjectId, forced: false);
        var refused = AssertSingleRefused(frames, b.ObjectId);
        Assert.Equal(0, refused.Forced);
        Assert.Equal(0, refused.AttackActive);
        Assert.Empty(RefusedOf(await w.DrainAsync()));
    }

    [Fact]
    public async Task Plain_click_on_party_mate_and_clan_mate_emit_refusal_with_attack_inactive()
    {
        var (rig, a, b, w) = await FieldTrioAsync();
        await using var _ = rig;

        rig.World.RunOnWorldThread(() => rig.World.FormQuestParty(a.Entity, b.Entity));
        var partyFrames = await SendAttackAsync(a, b.ObjectId, forced: false);
        var refused = AssertSingleRefused(partyFrames, b.ObjectId);
        Assert.Equal(0, refused.AttackActive);
        Assert.Empty(RefusedOf(await w.DrainAsync()));

        await using var rig2 = await NetMoveVisibilityRig.StartAsync(Ct, MobMap(FieldX, FieldY, FieldZ), "ar",
            combatRandom: new AlwaysLandCombatRandom());
        var leader = await rig2.JoinAsync(FieldX, FieldY, FieldZ);
        var member = await rig2.JoinAsync(FieldX + 40, FieldY, FieldZ);
        leader.Entity.Inventory!.Equip(leader.Entity.Inventory.Add(SquiresSword));
        int clanId = await ClanAsync(rig2, leader, "RefuseClan");
        Assert.True(rig2.World.SetClanLevel(clanId, 5));
        await InviteAndJoinAsync(rig2, leader, member);
        await leader.DrainAsync();
        var clanFrames = await SendAttackAsync(leader, member.ObjectId, forced: false);
        refused = AssertSingleRefused(clanFrames, member.ObjectId);
        Assert.Equal(0, refused.AttackActive);
    }

    [Fact]
    public async Task Plain_click_on_own_summon_emits_refusal_with_attack_inactive()
    {
        await using var rig = await NetMoveVisibilityRig.StartAsync(Ct, MobMap(-90518, 248260, -3568), "ar",
            combatRandom: new AlwaysLandCombatRandom());
        var owner = await rig.JoinAsync(-90518, 248260, -3568);
        owner.Entity.KnownSkills[SummonKat] = 1;
        owner.Entity.Inventory!.Equip(owner.Entity.Inventory.Add(SquiresSword));
        var kat = rig.World.RunOnWorldThread(() => rig.World.SpawnServitor(owner.Entity, SummonKat, 1)!);
        await owner.DrainAsync();
        var summonFrames = await SendAttackAsync(owner, kat.ObjectId, forced: false);
        var refused = AssertSingleRefused(summonFrames, kat.ObjectId);
        Assert.Equal(0, refused.AttackActive);
    }

    [Fact]
    public async Task Forced_auto_attack_then_plain_click_keeps_attack_active_and_swings_continue()
    {
        var (rig, a, b, _) = await FieldTrioAsync();
        await using var _ = rig;
        int hp = b.Entity.CurHp;

        await SendAttackAsync(a, b.ObjectId, forced: true);
        await rig.AdvanceAsync(2500);
        Assert.True(b.Entity.CurHp < hp || a.Entity.Intent.AutoAttackTargetId == b.ObjectId);
        hp = b.Entity.CurHp;

        var plainFrames = await SendAttackAsync(a, b.ObjectId, forced: false, selectFirst: false);
        var refused = AssertSingleRefused(plainFrames, b.ObjectId);
        Assert.Equal(0, refused.Forced);
        Assert.Equal(1, refused.AttackActive);

        await rig.AdvanceAsync(4000);
        Assert.True(b.Entity.CurHp < hp, "forced auto-attack should keep swinging after a plain-click refusal");
    }

    [Fact]
    public async Task Attack_during_cast_peace_zone_and_no_los_each_emit_one_refusal()
    {
        var map = MobMap(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ);
        await using var rig = await NetMoveVisibilityRig.StartAsync(Ct, map, "ar", combatRandom: new AlwaysLandCombatRandom());
        var caster = await rig.JoinAsync(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ);
        caster.Entity.Inventory!.Equip(caster.Entity.Inventory.Add(SquiresSword));
        caster.Entity.KnownSkills[PowerStrike] = 1;
        await caster.DrainAsync();
        Assert.Null(await rig.World.ExecuteAsync(caster.Entity.Session!, new SelectTargetCommand(MobId), Ct));
        await caster.Net.SendAsync(NetOpcode.UseSkill,
            NetCodec.EncodeUseSkill(new UseSkillNetMsg { SkillId = PowerStrike, TargetObjectId = MobId }), Ct);
        await caster.DrainAsync();
        Assert.True(caster.Entity.CastingUntilMs > rig.NowMs);

        AssertSingleRefused(await SendAttackAsync(caster, MobId, forced: true, selectFirst: false), MobId);

        // Elven Village spawn tile is inside a peace poly (see <see cref="ProvokeSkillTests.Players_in_a_peace_zone_are_not_forced_to_attack"/>).
        // NetMoveVisibilityRig uses injected geo, so load peace rows explicitly (production loads them only with default geo).
        await using var peaceRig = await NetMoveVisibilityRig.StartAsync(Ct, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        peaceRig.World.Peace = PeaceZones.LoadDefault();
        var peaceA = await peaceRig.JoinAsync(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ);
        var peaceB = await peaceRig.JoinAsync(NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ);
        peaceA.Entity.Inventory!.Equip(peaceA.Entity.Inventory.Add(SquiresSword));
        Assert.True(peaceRig.World.Peace.Contains(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ));
        AssertSingleRefused(await SendAttackAsync(peaceA, peaceB.ObjectId, forced: true), peaceB.ObjectId);

        var losGeo = NetPlayerLosTestsFixture.GeoWithWall();
        await using var losRig = await NetMoveVisibilityRig.StartAsync(Ct, map, "ar", combatRandom: new AlwaysLandCombatRandom(), geo: losGeo);
        var losAtk = await losRig.JoinAsync(NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ);
        losAtk.Entity.Inventory!.Equip(losAtk.Entity.Inventory.Add(SquiresSword));
        await losAtk.DrainAsync();
        Assert.Null(await losRig.World.ExecuteAsync(losAtk.Entity.Session!, new SelectTargetCommand(MobId), Ct));
        AssertSingleRefused(await SendAttackAsync(losAtk, MobId, forced: true, selectFirst: false), MobId);
    }

    [Fact]
    public async Task Mob_flagged_player_war_and_duel_attacks_do_not_emit_attack_refused()
    {
        var (rig, a, b, w) = await FieldTrioAsync();
        await using var _ = rig;

        await SendAttackAsync(a, MobId, forced: false);
        await rig.AdvanceAsync(1500);
        Assert.Empty(RefusedOf(await a.DrainAsync()));
        Assert.Empty(RefusedOf(await w.DrainAsync()));

        b.Entity.PvpFlagged = true;
        await SendAttackAsync(a, b.ObjectId, forced: false);
        await rig.AdvanceAsync(1500);
        Assert.Empty(RefusedOf(await a.DrainAsync()));

        await using var warRig = await NetMoveVisibilityRig.StartAsync(Ct, MobMap(FieldX, FieldY, FieldZ), "ar",
            combatRandom: new AlwaysLandCombatRandom());
        var aWar = await warRig.JoinAsync(FieldX, FieldY, FieldZ);
        var bWar = await warRig.JoinAsync(FieldX + 40, FieldY, FieldZ);
        aWar.Entity.Inventory!.Equip(aWar.Entity.Inventory.Add(SquiresSword));
        int warA = await ClanAsync(warRig, aWar, "WarA");
        int warB = await ClanAsync(warRig, bWar, "WarB");
        Assert.True(warRig.World.SetClanLevel(warA, 5));
        Assert.True(warRig.World.SetClanLevel(warB, 5));
        Assert.True(warRig.World.SetMutualWar(warA, warB));
        await SendAttackAsync(aWar, bWar.ObjectId, forced: false);
        await warRig.AdvanceAsync(1500);
        Assert.Empty(RefusedOf(await aWar.DrainAsync()));

        int duelX = NetTestKit.CombatX, duelY = NetTestKit.CombatY, duelZ = NetTestKit.CombatZ;
        await using var duelRig = await NetMoveVisibilityRig.StartAsync(Ct, MobMap(duelX, duelY, duelZ), "ar",
            combatRandom: new AlwaysLandCombatRandom());
        var duelA = await duelRig.JoinAsync(duelX, duelY, duelZ);
        var duelB = await duelRig.JoinAsync(duelX + 80, duelY, duelZ);
        duelA.Entity.Inventory!.Equip(duelA.Entity.Inventory.Add(SquiresSword));
        duelA.Entity.Level = duelB.Entity.Level = 60;
        Assert.Null(await duelRig.World.ExecuteAsync(duelA.Entity.Session!,
            new DuelCommand(new DuelCommandNetMsg { Kind = DuelCommandKind.Request, TargetName = duelB.Entity.Name }), Ct));
        Assert.Null(await duelRig.World.ExecuteAsync(duelB.Entity.Session!,
            new DuelCommand(new DuelCommandNetMsg { Kind = DuelCommandKind.Answer, Response = 1 }), Ct));
        for (int i = 0; i < 9; i++)
        {
            await duelRig.AdvanceAsync(1000);
            duelRig.World.RunOnWorldThread(duelRig.World.AdvanceDuels);
        }
        Assert.Equal(DuelFighterState.Duelling, duelA.Entity.DuelState);
        await SendAttackAsync(duelA, duelB.ObjectId, forced: false);
        await duelRig.AdvanceAsync(1500);
        Assert.Empty(RefusedOf(await duelA.DrainAsync()));
    }

    [Fact]
    public async Task First_attack_request_on_an_unselected_target_selects_only_without_attack_refused()
    {
        var (rig, a, _, w) = await FieldTrioAsync();
        await using var _ = rig;

        await a.Net.SendAsync(NetOpcode.AttackRequest,
            NetCodec.EncodeAttackRequest(new AttackRequestNetMsg { TargetObjectId = MobId, Forced = true }), Ct);
        await a.DrainAsync();
        Assert.Equal(MobId, a.Entity.Session!.SelectedTargetId);
        Assert.Empty(RefusedOf(await a.DrainAsync()));
        Assert.Empty(RefusedOf(await w.DrainAsync()));
    }
}

/// <summary>Expose LOS geo builder for <see cref="NetAttackRefusedWireTests"/> without duplicating cells.</summary>
static file class NetPlayerLosTestsFixture
{
    public static GeoEngine GeoWithWall()
    {
        var region = GeoEngine.Region.Flat1((short)NetTestKit.ElfZ);
        region.SetComplexBlock(103, 66, (cx, cy) =>
            cx >= 6 ? ((short)(NetTestKit.ElfZ + 600), (byte)0) : ((short)NetTestKit.ElfZ, GeoEngine.All));
        var geo = new GeoEngine();
        geo.SetRegion(21, 19, region);
        return geo;
    }
}
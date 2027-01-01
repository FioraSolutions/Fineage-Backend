using Fineage.Accounts;
using Fineage.Login;
using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.SevenSigns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>EnterWorld.java</c> self burst parity (FIN-1038 PR A): <c>FriendList</c>, <c>ExStorageMaxCount</c>,
/// <c>PledgeSkillList</c>, Seal of Strife passives on the skill list, and relog <c>AbnormalStatusUpdate</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NetEnterWorldSnapshotTests
{
    const int ClanMight = 376;

    static SessionLifecyclePacketHandler EnterHandler(NetTestKit kit)
    {
        var tokens = ZoneHandoffTestKit.HandoffStore(kit.Store, kit.World);
        return new SessionLifecyclePacketHandler(
            tokens,
            kit.Store,
            ZoneCharacterLobby.Create(kit.World, kit.Store, tokens, TimeProvider.System),
            kit.World,
            new EntityIdMap(),
            new NetPresenceHub(),
            () => kit.Now,
            _ => 0,
            (_, _, _, _) => Task.CompletedTask,
            _ => 0,
            ZoneTestAuth.Policy(),
            WorldStatePunishments.Gate(kit.Store));
    }

    static List<ushort> SelfOpcodes(EnterSnapshot snapshot) =>
        snapshot.Self.Select(s => s.Opcode).ToList();

    [Fact]
    public async Task Fresh_enter_self_burst_includes_friend_list_storage_caps_and_order()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, entity) = await kit.EnterAsync();
        var self = EntityId.FromObjectId(entity.ObjectId, 1);
        var snapshot = EnterHandler(kit).CommitEnterSnapshot(session, self, entity);
        var opcodes = SelfOpcodes(snapshot);

        Assert.Contains(NetOpcode.FriendList, opcodes);
        Assert.Contains(NetOpcode.ExStorageMaxCount, opcodes);
        Assert.True(opcodes.IndexOf(NetOpcode.FriendList) > opcodes.IndexOf(NetOpcode.UserInfo));
        Assert.True(opcodes.IndexOf(NetOpcode.FriendList) < opcodes.IndexOf(NetOpcode.ItemList));
        Assert.True(opcodes.IndexOf(NetOpcode.ExStorageMaxCount) > opcodes.IndexOf(NetOpcode.ShortCutInit));

        var storageSlot = snapshot.Self.First(s => s.Opcode == NetOpcode.ExStorageMaxCount);
        var storage = (ExStorageMaxCountNetMsg)storageSlot.Message!;
        var expected = AcisEnterStorageLimits.ForPlayer(entity.Race);
        Assert.Equal(expected.Inventory, storage.InventoryLimit);
        Assert.Equal(expected.Warehouse, storage.WarehouseLimit);
        Assert.Equal(AcisEnterStorageLimits.FreightSlots, storage.FreightLimit);
        Assert.Equal(expected.PrivateSell, storage.PrivateSellLimit);
        Assert.Equal(expected.PrivateBuy, storage.PrivateBuyLimit);
        Assert.Equal(AcisEnterStorageLimits.DwarfRecipeLimit, storage.DwarfRecipeLimit);
        Assert.Equal(AcisEnterStorageLimits.CommonRecipeLimit, storage.CommonRecipeLimit);
    }

    [Fact]
    public async Task Clan_member_burst_leads_with_pledge_skill_list_from_clan_book()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var leader = kit.Create(level: ClanProtocol.MinCreateLevel);
        var member = kit.Create(level: ClanProtocol.MinCreateLevel);
        var (leaderSession, leaderEntity) = await kit.EnterAsync(leader);
        Assert.Null(await kit.World.TryClanCreateAsync(
            leaderSession, new ClanCreateRequestMsg { Name = "Myth" }, kit.Now, default));

        int clanId = leaderEntity.ClanId;
        Assert.True(kit.World.SetClanLevel(clanId, 6));
        Assert.True(kit.World.TrySetClanSkill(clanId, ClanMight, 3));

        var (memberSession, memberEntity) = await kit.EnterAsync(member);
        Assert.Null(await kit.World.TryClanInviteAsync(
            leaderSession, new ClanInviteRequestMsg { TargetObjectId = memberEntity.ObjectId }, kit.Now, default));
        Assert.Null(await kit.World.TryClanAnswerAsync(
            memberSession, new ClanAnswerJoinRequestMsg { RequestorObjectId = leaderEntity.ObjectId, Response = 1 },
            kit.Now, default));

        var self = EntityId.FromObjectId(memberEntity.ObjectId, 1);
        var snapshot = EnterHandler(kit).CommitEnterSnapshot(memberSession, self, memberEntity);
        var opcodes = SelfOpcodes(snapshot);
        int pledgeIdx = opcodes.IndexOf(NetOpcode.PledgeSkillList);
        Assert.True(pledgeIdx >= 0);
        Assert.True(pledgeIdx < opcodes.IndexOf(NetOpcode.EntitySpawn));

        var pledge = (PledgeSkillListNetMsg)snapshot.Self.First(s => s.Opcode == NetOpcode.PledgeSkillList).Message!;
        Assert.Contains(pledge.Skills, row => row.SkillId == ClanMight && row.Level == 3);
    }

    static readonly DateTimeOffset SevenSignsStart = new(2026, 10, 26, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Strife_validation_grants_victor_passive_on_skill_list_capture()
    {
        var clock = new MutableGameClock(SevenSignsStart);
        var engine = new SevenSignsEngine(clock.UtcNow);
        var notices = new List<SevenSignsNotice>();
        AdvanceToStrifeValidation(engine, clock, notices);

        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            sevenSigns: engine,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        // Object id 1 joined Dawn/Strife during competition (aCis victor passive targets competition cabal).
        var player = new ZoneEntity { ObjectId = 1, Kind = ZoneEntityKind.Player, ClassId = 0, Level = 20 };
        world.SyncEnterStrifeGearSkills(player);
        var capture = EnterSkillCapture.From(player, clock.UtcNow.ToUnixTimeMilliseconds());
        var skills = capture.ToSkillListMsg().Skills ?? [];
        Assert.Contains(skills, s => s.SkillId == ZoneWorld.StrifeVictorSkillId && s.Level == 1);
    }

    [Fact]
    public async Task Relog_after_buff_carries_AbnormalStatusUpdate_in_enter_burst()
    {
        const int windShackle = 1206;
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var who = kit.Create(level: 20);
        var (session, entity) = await kit.EnterAsync(who);
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.True(ZoneAbnormals.Apply(entity.Abnormals, windShackle, 1, durationSeconds: 30, nowUnixMs: now,
            skillLevel: 1, slot: "SPEED_DOWN"));
        await kit.World.LeaveAsync(session, CancellationToken.None);

        var (relogSession, relogEntity) = await kit.EnterAsync(who);
        var self = EntityId.FromObjectId(relogEntity.ObjectId, 1);
        var snapshot = EnterHandler(kit).CommitEnterSnapshot(relogSession, self, relogEntity);
        var abnormal = snapshot.Self.FirstOrDefault(s => s.Opcode == NetOpcode.AbnormalStatusUpdate);
        Assert.NotEqual(default, abnormal);
        var wire = (AbnormalStatusUpdateMsg)abnormal.Message!;
        Assert.Equal(relogEntity.ObjectId, wire.ObjectId);
        Assert.Contains(wire.Effects ?? [], e => e.Id == windShackle);
    }

    static void AdvanceToStrifeValidation(SevenSignsEngine engine, MutableGameClock clock, List<SevenSignsNotice> notices)
    {
        clock.UtcNow = SevenSignsStart.AddMinutes(15);
        Assert.True(engine.TryAdvance(clock.UtcNow, notices));
        for (int i = 0; i < 10; i++)
            Assert.Null(engine.TryJoin(i + 1, 1, false, SevenSignsCabal.Dawn, SevenSignsSeal.Strife, null, notices));
        Assert.Null(engine.TryContribute(1, 1, 0, 0));
        clock.UtcNow = engine.NextChange;
        Assert.True(engine.TryAdvance(clock.UtcNow, notices));
        clock.UtcNow = engine.NextChange;
        Assert.True(engine.TryAdvance(clock.UtcNow, notices));
        Assert.True(engine.Effects().SealValidation);
        Assert.Equal(SevenSignsCabal.Dawn, engine.Effects().StrifeOwner);
    }
}
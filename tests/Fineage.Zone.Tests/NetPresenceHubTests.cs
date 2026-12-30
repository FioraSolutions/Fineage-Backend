using System.Net;
using System.Net.Sockets;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
public sealed class NetPresenceHubTests
{
    [Fact]
    public void Remote_spawn_and_despawn_codec_round_trip()
    {
        var entity = new ZoneEntity
        {
            ObjectId = 7,
            Kind = ZoneEntityKind.Player,
            Name = "Peer",
            ClassId = 0,
            Race = 0,
            Sex = 0,
            X = 10,
            Y = 20,
            Z = 30,
            RunSpeed = 120,
            WalkSpeed = 80,
            Running = true
        };
        var spawn = NetEnterWorldProjector.BuildRemoteSpawn(entity, EntityId.FromObjectId(7, 1u));
        Assert.False(spawn.IsSelf);
        Assert.Equal("Peer", spawn.Name);
        Assert.Equal(10, spawn.X);
        Assert.Equal(EntityKindNet.Player, spawn.Kind);

        var again = NetCodec.DecodeEntitySpawn(NetCodec.EncodeEntitySpawn(spawn));
        Assert.False(again.IsSelf);
        Assert.Equal(spawn.EntityValue, again.EntityValue);

        var despawn = new EntityDespawnMsg
        {
            EntityValue = spawn.EntityValue,
            EntityGeneration = spawn.EntityGeneration
        };
        var round = NetCodec.DecodeEntityDespawn(NetCodec.EncodeEntityDespawn(despawn));
        Assert.Equal(despawn.EntityValue, round.EntityValue);
        Assert.Equal(despawn.EntityGeneration, round.EntityGeneration);
    }

    [Fact]
    public void Stale_connection_cannot_unregister_the_object_id_a_newer_connection_owns()
    {
        // World object ids are reused the moment a player leaves. A connection still tearing down must not
        // remove the entry a newer connection just claimed, or the newcomer stops receiving presence fanout.
        var hub = new NetPresenceHub();
        Assert.False(hub.TryGet(1, out _, out _));
        hub.Unregister(1);
        Assert.False(hub.TryGet(1, out _, out _));

        using var lone = new SocketPair();
        hub.Register(42, lone.Connection, EntityId.FromObjectId(42, 1u));
        Assert.True(hub.TryGet(42, out var live, out var liveId));
        Assert.Same(lone.Connection, live);
        Assert.Equal(EntityId.FromObjectId(42, 1u), liveId);
        Assert.True(hub.Unregister(42, lone.Connection));
        Assert.False(hub.TryGet(42, out _, out _));

        using var oldSide = new SocketPair();
        using var newSide = new SocketPair();
        var entityId = EntityId.FromObjectId(1, 1u);
        hub.Register(1, oldSide.Connection, entityId);
        hub.Register(1, newSide.Connection, entityId);

        Assert.False(hub.Unregister(1, oldSide.Connection));
        Assert.True(hub.TryGet(1, out var conn, out _));
        Assert.Same(newSide.Connection, conn);

        Assert.True(hub.Unregister(1, newSide.Connection));
        Assert.False(hub.TryGet(1, out _, out _));
    }

    /// <summary>Two loopback sockets whose server ends back a <see cref="NetConnection"/>.</summary>
    sealed class SocketPair : IDisposable
    {
        readonly TcpListener _listener;
        readonly NetServerSession _session;

        public SocketPair()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            ClientSide = new TcpClient();
            ClientSide.Connect((IPEndPoint)_listener.LocalEndpoint);
            TcpClient serverSide = _listener.AcceptTcpClient();
            _session = NetServerTestPeer.OpenAuthenticated(serverSide, inboxCapacity: 8);
            Connection = _session.Connection;
        }

        public TcpClient ClientSide { get; }
        public NetConnection Connection { get; }

        public void Dispose()
        {
            _session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            ClientSide.Dispose();
            _listener.Stop();
        }
    }

    [Fact]
    public void Quest_list_codec_round_trip()
    {
        var list = new QuestListNetMsg
        {
            Active =
            [
                new QuestJournalEntryNet
                {
                    QuestId = 201,
                    Name = "Tutor",
                    State = 1,
                    Cond = 2,
                    ProgressFlags = 0,
                    JournalWord = 2,
                    Repeatable = false
                }
            ],
            CompletedMask = new byte[128],
            CompletedQuestIds = [1, 2],
            MaxActive = 25,
            RewardSets =
            [
                new QuestJournalRewardSetNet
                {
                    QuestId = 201,
                    Rows =
                    [
                        new QuestJournalRewardNet { Kind = 2, Count = 50, Label = "Experience" }
                    ]
                }
            ]
        };
        list.CompletedMask[0] = 0x03;
        var again = NetCodec.DecodeQuestList(NetCodec.EncodeQuestList(list));
        Assert.Equal(201, again.Active[0].QuestId);
        Assert.Equal("Tutor", again.Active[0].Name);
        Assert.Equal(2, again.Active[0].JournalWord);
        Assert.Equal(0x03, again.CompletedMask[0]);
        Assert.Equal(new[] { 1, 2 }, again.CompletedQuestIds);
        Assert.Equal(25, again.MaxActive);
        var reward = Assert.Single(again.RewardSets);
        Assert.Equal(201, reward.QuestId);
        Assert.Equal(50, Assert.Single(reward.Rows).Count);
        Assert.Equal(201, NetCodec.DecodeRequestQuestAbort(NetCodec.EncodeRequestQuestAbort(
            new RequestQuestAbortNetMsg { QuestId = 201 })).QuestId);
        Assert.Empty(NetCodec.EncodeRequestQuestList());
    }

    [Fact]
    public void Party_codec_round_trip()
    {
        var invite = new PartyInviteRequestNetMsg { TargetObjectId = 9, ItemDistribution = 1 };
        Assert.Equal(9, NetCodec.DecodePartyInviteRequest(NetCodec.EncodePartyInviteRequest(invite)).TargetObjectId);

        var answer = new PartyAnswerJoinRequestNetMsg { RequestorObjectId = 3, Response = 1 };
        Assert.Equal(1, NetCodec.DecodePartyAnswerJoinRequest(NetCodec.EncodePartyAnswerJoinRequest(answer)).Response);

        Assert.Empty(NetCodec.EncodePartyLeaveRequest());
        Assert.Equal(7, NetCodec.DecodePartyKickRequest(NetCodec.EncodePartyKickRequest(
            new PartyKickRequestNetMsg { TargetObjectId = 7 })).TargetObjectId);

        var ask = new PartyAskJoinNetMsg { RequestorObjectId = 2, RequestorName = "Lead", ItemDistribution = 0 };
        Assert.Equal("Lead", NetCodec.DecodePartyAskJoin(NetCodec.EncodePartyAskJoin(ask)).RequestorName);
        Assert.Equal(1, NetCodec.DecodePartyJoinResult(NetCodec.EncodePartyJoinResult(
            new PartyJoinResultNetMsg { Response = 1 })).Response);

        var list = new PartyMemberListNetMsg
        {
            LeaderObjectId = 2,
            PartyId = 5,
            Members =
            [
                new PartyMemberEntryNet
                {
                    ObjectId = 2,
                    Name = "Lead",
                    ClassId = 0,
                    Level = 10,
                    CurHp = 100,
                    MaxHp = 100,
                    CurMp = 50,
                    MaxMp = 50
                }
            ]
        };
        var again = NetCodec.DecodePartyMemberList(NetCodec.EncodePartyMemberList(list));
        Assert.Equal(5, again.PartyId);
        Assert.Equal("Lead", again.Members[0].Name);
        Assert.Equal(100, again.Members[0].MaxHp);
    }

    [Fact]
    public void Trade_codec_round_trip()
    {
        Assert.Equal(9, NetCodec.DecodeTradeRequest(NetCodec.EncodeTradeRequest(
            new TradeRequestNetMsg { TargetObjectId = 9 })).TargetObjectId);
        Assert.Equal(1, NetCodec.DecodeTradeAnswerRequest(NetCodec.EncodeTradeAnswerRequest(
            new TradeAnswerRequestNetMsg { RequestorObjectId = 2, Response = 1 })).Response);
        Assert.Equal(5L, NetCodec.DecodeTradeAddItemRequest(NetCodec.EncodeTradeAddItemRequest(
            new TradeAddItemRequestNetMsg { InventoryObjectId = 4, Count = 5 })).Count);
        Assert.Equal(0, NetCodec.DecodeTradeDoneRequest(NetCodec.EncodeTradeDoneRequest(
            new TradeDoneRequestNetMsg { Response = 0 })).Response);

        Assert.Equal("Seller", NetCodec.DecodeTradeAsk(NetCodec.EncodeTradeAsk(
            new TradeAskNetMsg { RequestorObjectId = 2, RequestorName = "Seller" })).RequestorName);
        Assert.Equal(1, NetCodec.DecodeTradeRequestResult(NetCodec.EncodeTradeRequestResult(
            new TradeRequestResultNetMsg { Response = 1 })).Response);
        Assert.Equal("Buyer", NetCodec.DecodeTradeStart(NetCodec.EncodeTradeStart(
            new TradeStartNetMsg { PartnerObjectId = 3, PartnerName = "Buyer" })).PartnerName);

        var offer = new TradeOfferUpdateNetMsg
        {
            IsOwn = 1,
            InventoryObjectId = 8,
            ItemId = 57,
            Count = 100,
            EnchantLevel = 0
        };
        Assert.Equal(57, NetCodec.DecodeTradeOfferUpdate(NetCodec.EncodeTradeOfferUpdate(offer)).ItemId);
        Assert.Equal(1, NetCodec.DecodeTradeConfirmState(NetCodec.EncodeTradeConfirmState(
            new TradeConfirmStateNetMsg { SelfConfirmed = 1, PartnerConfirmed = 0 })).SelfConfirmed);
        Assert.Equal(1, NetCodec.DecodeTradeFinished(NetCodec.EncodeTradeFinished(
            new TradeFinishedNetMsg { Response = 1 })).Response);
    }

    [Fact]
    public void Shop_codec_round_trip()
    {
        var buy = new BuyListNetMsg
        {
            NpcObjectId = 1,
            ListId = 3001000,
            Items = [new BuyListItemNet { ItemId = 57, Price = 1, Count = -1 }]
        };
        var buyAgain = NetCodec.DecodeBuyList(NetCodec.EncodeBuyList(buy));
        Assert.Equal(3001000, buyAgain.ListId);
        Assert.Single(buyAgain.Items);

        var sell = new SellListNetMsg
        {
            NpcObjectId = 1,
            Items = [new SellListItemNet { ObjectId = 9, ItemId = 1, Count = 2, Price = 3, EnchantLevel = 0 }]
        };
        Assert.Equal(9, NetCodec.DecodeSellList(NetCodec.EncodeSellList(sell)).Items[0].ObjectId);

        var multi = new MultiSellListNetMsg
        {
            NpcObjectId = 1,
            ListId = 1,
            Entries =
            [
                new MultiSellEntryNet
                {
                    EntryId = 5,
                    Ingredients = [new MultiSellPartNet { ItemId = 57, Count = 10 }],
                    Products = [new MultiSellPartNet { ItemId = 17, Count = 1 }]
                }
            ]
        };
        var multiAgain = NetCodec.DecodeMultiSellList(NetCodec.EncodeMultiSellList(multi));
        Assert.Equal(5, multiAgain.Entries[0].EntryId);
        Assert.Equal(57, multiAgain.Entries[0].Ingredients[0].ItemId);

        Assert.Equal(100, NetCodec.DecodeShopBalance(NetCodec.EncodeShopBalance(new ShopBalanceNetMsg { Adena = 100 })).Adena);
        Assert.Equal(7, NetCodec.DecodeRequestBuyItem(NetCodec.EncodeRequestBuyItem(new RequestBuyItemNetMsg
        {
            NpcObjectId = 1,
            ListId = 2,
            Items = [new ShopCountNet { ItemId = 7, Count = 3 }]
        })).Items[0].ItemId);
    }

    [Fact]
    public void Npc_talk_bypass_html_codec_round_trip()
    {
        Assert.Equal(9, NetCodec.DecodeNpcTalk(NetCodec.EncodeNpcTalk(new NpcTalkNetMsg { NpcObjectId = 9 })).NpcObjectId);

        var bypass = new BypassRequestNetMsg { NpcObjectId = 9, Command = "Chat 1" };
        var bypassAgain = NetCodec.DecodeBypassRequest(NetCodec.EncodeBypassRequest(bypass));
        Assert.Equal("Chat 1", bypassAgain.Command);

        var html = new NpcHtmlNetMsg { NpcObjectId = 9, NpcId = 30006, Html = "<html/>", ItemId = 0 };
        var htmlAgain = NetCodec.DecodeNpcHtml(NetCodec.EncodeNpcHtml(html));
        Assert.Equal(30006, htmlAgain.NpcId);
        Assert.Equal("<html/>", htmlAgain.Html);

        var spawn = new EntitySpawnMsg
        {
            EntityValue = 1,
            EntityGeneration = 1,
            Kind = EntityKindNet.Npc,
            Name = "Guide",
            TemplateId = 30006,
            Attackable = false,
            Running = true
        };
        var spawnAgain = NetCodec.DecodeEntitySpawn(NetCodec.EncodeEntitySpawn(spawn));
        Assert.False(spawnAgain.Attackable);
        Assert.Equal(30006, spawnAgain.TemplateId);
    }

    [Fact]
    public void Abnormal_status_update_codec_round_trip()
    {
        var update = new AbnormalStatusUpdateNetMsg
        {
            ObjectId = 7,
            Effects =
            [
                new AbnormalEffectNet { Id = 1204, Value = 1, DurationSeconds = 1200, Slot = "SLEEP", Visual = "STEALTH" }
            ]
        };
        var again = NetCodec.DecodeAbnormalStatusUpdate(NetCodec.EncodeAbnormalStatusUpdate(update));
        Assert.Equal(7, again.ObjectId);
        Assert.Single(again.Effects);
        Assert.Equal(1204, again.Effects[0].Id);
        Assert.Equal(1200, again.Effects[0].DurationSeconds);
        Assert.Equal("SLEEP", again.Effects[0].Slot);
        Assert.Equal("STEALTH", again.Effects[0].Visual);
    }

    [Fact]
    public void Revive_and_teleport_codec_round_trip()
    {
        Assert.Equal(0, NetCodec.DecodeReviveRequest(NetCodec.EncodeReviveRequest(new ReviveRequestNetMsg { Action = 0 })).Action);
        Assert.Equal(42, NetCodec.DecodeRevive(NetCodec.EncodeRevive(new ReviveNetMsg { ObjectId = 42 })).ObjectId);

        var tp = new TeleportToLocationNetMsg { ObjectId = 42, X = 1, Y = 2, Z = 3, Heading = 90 };
        var tpAgain = NetCodec.DecodeTeleportToLocation(NetCodec.EncodeTeleportToLocation(tp));
        Assert.Equal(1, tpAgain.X);
        Assert.Equal(2, tpAgain.Y);
        Assert.Equal(3, tpAgain.Z);
        Assert.Equal(90, tpAgain.Heading);
    }

    [Fact]
    public void Use_skill_and_magic_skill_use_codec_round_trip()
    {
        var use = new UseSkillNetMsg { SkillId = 1147, TargetObjectId = 9, CtrlPressed = true };
        var useAgain = NetCodec.DecodeUseSkill(NetCodec.EncodeUseSkill(use));
        Assert.Equal(1147, useAgain.SkillId);
        Assert.Equal(9, useAgain.TargetObjectId);
        Assert.True(useAgain.CtrlPressed);

        var cast = new MagicSkillUseNetMsg
        {
            CasterObjectId = 1,
            TargetObjectId = 9,
            SkillId = 1147,
            SkillLevel = 1,
            HitTimeMs = 1200,
            ReuseDelayMs = 3000
        };
        var castAgain = NetCodec.DecodeMagicSkillUse(NetCodec.EncodeMagicSkillUse(cast));
        Assert.Equal(1147, castAgain.SkillId);
        Assert.Equal(1200, castAgain.HitTimeMs);
        Assert.Equal(3000, castAgain.ReuseDelayMs);
    }

    [Fact]
    public void Drop_use_unequip_codec_round_trip()
    {
        var drop = new DropItemRequestNetMsg { ObjectId = 5, Count = 2, X = 1, Y = 2, Z = 3 };
        var dropAgain = NetCodec.DecodeDropItemRequest(NetCodec.EncodeDropItemRequest(drop));
        Assert.Equal(5, dropAgain.ObjectId);
        Assert.Equal(2, dropAgain.Count);

        Assert.Equal(9, NetCodec.DecodeUseItem(NetCodec.EncodeUseItem(new UseItemNetMsg { ObjectId = 9 })).ObjectId);
        Assert.Equal(7, NetCodec.DecodeUnequipItem(NetCodec.EncodeUnequipItem(new UnequipItemNetMsg { PaperdollSlot = 7 })).PaperdollSlot);
    }

    [Fact]
    public void Npc_presence_spawn_uses_npc_kind_and_template()
    {
        var entity = new ZoneEntity
        {
            ObjectId = 9001,
            Kind = ZoneEntityKind.Npc,
            NpcId = 4416,
            Name = "Gremlin",
            X = 100,
            Y = 200,
            Z = -3000,
            RunSpeed = 110,
            WalkSpeed = 50,
            Running = true,
            Attackable = true
        };
        var spawn = NetEnterWorldProjector.BuildNpcSpawn(entity, EntityId.FromObjectId(9001, 1u));
        Assert.Equal(EntityKindNet.Npc, spawn.Kind);
        Assert.False(spawn.IsSelf);
        Assert.Equal(4416, spawn.TemplateId);
        Assert.Equal("Gremlin", spawn.Name);

        var viaPresence = NetEnterWorldProjector.BuildPresenceSpawn(entity, EntityId.FromObjectId(9001, 1u));
        Assert.Equal(EntityKindNet.Npc, viaPresence.Kind);
        Assert.Equal(4416, viaPresence.TemplateId);

        var round = NetCodec.DecodeEntitySpawn(NetCodec.EncodeEntitySpawn(spawn));
        Assert.Equal(EntityKindNet.Npc, round.Kind);
        Assert.Equal(4416, round.TemplateId);
    }

    [Fact]
    public void EntitySpawn_patkspd_roundtrips_and_npc_spawn_fills_template()
    {
        var npc = new EntitySpawnMsg
        {
            EntityValue = 1,
            EntityGeneration = 1,
            Kind = EntityKindNet.Npc,
            Name = "Wolf",
            PAtkSpd = 400
        };
        Assert.Equal(400, NetCodec.DecodeEntitySpawn(NetCodec.EncodeEntitySpawn(npc)).PAtkSpd);

        var entity = new ZoneEntity
        {
            ObjectId = 42,
            Kind = ZoneEntityKind.Npc,
            NpcId = 20332,
            PAtkSpd = 320,
            Attackable = true
        };
        var built = NetEnterWorldProjector.BuildNpcSpawn(entity, EntityId.FromObjectId(42, 1u));
        Assert.Equal(320, built.PAtkSpd);

        entity = new ZoneEntity { ObjectId = 43, Kind = ZoneEntityKind.Npc, NpcId = 1, Attackable = true };
        built = NetEnterWorldProjector.BuildNpcSpawn(entity, EntityId.FromObjectId(43, 1u));
        Assert.Equal(Fineage.Zone.Combat.ZoneCombat.DefaultNpcPAtkSpd, built.PAtkSpd);
    }
}

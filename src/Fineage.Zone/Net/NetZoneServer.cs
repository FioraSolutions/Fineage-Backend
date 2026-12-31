using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.World;
using NetReject = Fineage.Net.Contract.RejectMsg;

namespace Fineage.Zone.Net;

/// <summary>
/// Fineage Net zone path. Reuses <see cref="ZoneWorld.TryEnterAsync"/> / <see cref="ZoneWorld.TryMoveAsync"/>;
/// Net packets are the only client-facing transport; presence (spawn / move / despawn) is fanned out via
/// <see cref="NetPresenceHub"/>.
/// </summary>
public sealed partial class NetZoneServer
{
    readonly IHandoffStore _handoff;
    readonly IAccountStore _accounts;
    readonly CharacterLobbyService _lobby;
    readonly ZoneWorld _world;
    readonly TimeProvider _time;
    readonly EntityIdMap _ids;
    readonly NetPresenceHub _presence;
    readonly Func<DateTimeOffset> _clock;
    readonly int _maxMessagesPerSecond;
    readonly TimeSpan _idleTimeout;
    readonly bool _adminCommands;
    readonly EnchantPacketHandler _enchant;
    readonly AugmentPacketHandler _augment;
    readonly ClanPacketHandler _clan;
    readonly TradePacketHandler _trade;
    readonly PartyPacketHandler _party;
    readonly CommandChannelPacketHandler _commandChannel;
    readonly PartyMatchPacketHandler _partyMatch;
    readonly CommunityBoardPacketHandler _communityBoard;
    readonly PetitionPacketHandler _petition;
    readonly FriendPacketHandler _friends;
    readonly WeddingPacketHandler _wedding;
    readonly ShortcutActionPacketHandler _shortcutActions;
    readonly QuestPacketHandler _quests;
    readonly WarehousePacketHandler _warehouse;
    readonly FreightPacketHandler _freight;
    readonly ShopPacketHandler _shop;
    readonly NpcTalkPacketHandler _npcTalk;
    readonly PrivateStorePacketHandler _privateStore;
    readonly CombatPacketHandler _combat;
    readonly InventoryActionPacketHandler _inventoryActions;
    readonly SkillLearnPacketHandler _skillLearn;
    readonly SkillEnchantPacketHandler _skillEnchant;
    readonly RecipePacketHandler _recipes;
    readonly UserCommandPacketHandler _userCommands;
    readonly ChatPacketHandler _chat;
    readonly WorldEventPacketHandler _worldEvents;
    readonly MovementPacketHandler _movement;
    readonly CharacterActionPacketHandler _characterActions;
    readonly NetKnownlistFanout _knownlist;
    readonly SessionLifecyclePacketHandler _session;
    readonly NetWorldEventPublisher _events;
    readonly AuthThrottlePolicy _authThrottle;

    // Combat trace (Debug default): net.tx line per frame written to a client socket.
    static NetZoneServer() => Combat.NetPacketTrace.Install();

    public NetZoneServer(
        IHandoffStore handoff,
        ZoneWorld world,
        TimeProvider time,
        AuthThrottlePolicy authThrottle,
        IAccountStore accounts,
        CharacterLobbyService lobby,
        Func<DateTimeOffset>? clock = null,
        NetPresenceHub? presence = null,
        int? maxMessagesPerSecond = null,
        TimeSpan? idleTimeout = null,
        bool? adminCommands = null)
    {
        _handoff = handoff ?? throw new ArgumentNullException(nameof(handoff));
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        _lobby = lobby ?? throw new ArgumentNullException(nameof(lobby));
        _world = world;
        _ids = world.EntityWireGenerations as EntityIdMap
               ?? throw new InvalidOperationException(
                   $"{nameof(ZoneWorld)}.{nameof(ZoneWorld.EntityWireGenerations)} must be an {nameof(EntityIdMap)}.");
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _authThrottle = authThrottle ?? throw new ArgumentNullException(nameof(authThrottle));
        // Character durable state is loaded by ZoneWorld.TryEnterAsync via the shared store.
        _presence = presence ?? new NetPresenceHub();
        // Auth handoff expiry and idle are real time, not simulation time: wall-only.
        _clock = clock ?? (() => Fineage.Zone.Time.SystemZoneTime.Instance.UtcNow);
        _maxMessagesPerSecond = maxMessagesPerSecond ?? ZoneNetSettings.MaxMessagesPerSecond;
        _idleTimeout = idleTimeout ?? TcpSessionSettings.IdleTimeout;
        _adminCommands = adminCommands ?? world.AdminEnabled;
        _enchant = new EnchantPacketHandler(_world, RejectAsync);
        _augment = new AugmentPacketHandler(_world, RejectAsync);
        _clan = new ClanPacketHandler(_world, RejectAsync);
        _trade = new TradePacketHandler(_world, RejectAsync);
        _party = new PartyPacketHandler(_world, RejectAsync);
        _commandChannel = new CommandChannelPacketHandler(_world, RejectAsync);
        _partyMatch = new PartyMatchPacketHandler(_world, RejectAsync);
        _communityBoard = new CommunityBoardPacketHandler(_world, RejectAsync);
        _petition = new PetitionPacketHandler(_world, RejectAsync);
        _friends = new FriendPacketHandler(_world, RejectAsync);
        _wedding = new WeddingPacketHandler(_world, RejectAsync);
        _shortcutActions = new ShortcutActionPacketHandler(_world, RejectAsync);
        _quests = new QuestPacketHandler(_world, RejectAsync);
        _warehouse = new WarehousePacketHandler(_world, RejectAsync);
        _freight = new FreightPacketHandler(_world, RejectAsync);
        _shop = new ShopPacketHandler(_world, RejectAsync);
        _npcTalk = new NpcTalkPacketHandler(_world, RejectAsync);
        _privateStore = new PrivateStorePacketHandler(_world, RejectAsync);
        _combat = new CombatPacketHandler(_world, RejectAsync);
        _inventoryActions = new InventoryActionPacketHandler(_world, RejectAsync);
        _skillLearn = new SkillLearnPacketHandler(_world, RejectAsync);
        _skillEnchant = new SkillEnchantPacketHandler(_world, RejectAsync);
        _recipes = new RecipePacketHandler(_world, RejectAsync);
        _userCommands = new UserCommandPacketHandler(_world);
        _chat = new ChatPacketHandler(_world, RejectAsync);
        _worldEvents = new WorldEventPacketHandler(_world, _adminCommands, RejectAsync);
        _knownlist = new NetKnownlistFanout(_world, _ids, _presence, PlayerSpawnPAtkSpd, PlayerSpawnMAtkSpd);
        _movement = new MovementPacketHandler(_world, RejectAsync);
        _characterActions = new CharacterActionPacketHandler(_world, RejectAsync);
        _session = new SessionLifecyclePacketHandler(
            _handoff,
            _accounts,
            _lobby,
            _world,
            _ids,
            _presence,
            _clock,
            PlayerSpawnPAtkSpd,
            RejectAsync,
            PlayerSpawnMAtkSpd,
            _authThrottle,
            WorldStatePunishments.Gate(_accounts));
        _events = new NetWorldEventPublisher(_world, _ids, _presence, _knownlist, PlayerSpawnPAtkSpd, PlayerSpawnMAtkSpd);
        _events.BindRejectAsync(RejectAsync);
        _world.NetBridge = _events;
        if (!ReferenceEquals(_ids, world.EntityWireGenerations))
            throw new InvalidOperationException(
                $"{nameof(NetZoneServer)} requires {nameof(ZoneWorld)}.{nameof(ZoneWorld.EntityWireGenerations)} to be the same {nameof(EntityIdMap)} instance.");
    }

    int PlayerSpawnPAtkSpd(ZoneEntity entity) =>
        entity.Kind == ZoneEntityKind.Player ? _world.PeerVisiblePAtkSpd(entity) : 0;

    int PlayerSpawnMAtkSpd(ZoneEntity entity) =>
        entity.Kind == ZoneEntityKind.Player ? _world.PeerVisibleMAtkSpd(entity) : 0;

    internal static UserInfoNetMsg ToNetUserInfo(Fineage.Protocol.UserInfoMsg info) =>
        NetWorldEventPublisher.ToNetUserInfo(info);

    internal static EtcStatusUpdateNetMsg ToNetEtcStatus(Fineage.Protocol.EtcStatusUpdateMsg status, int objectId) =>
        NetWorldEventPublisher.ToNetEtcStatus(status, objectId);

    internal static PledgeStatusNetMsg ToNetPledgeStatus(Fineage.Protocol.PledgeStatusChangedMsg status) =>
        NetWorldEventPublisher.ToNetPledgeStatus(status);

    internal static PledgeMemberListNetMsg ToNetPledgeMemberList(Fineage.Protocol.PledgeMemberListMsg list) =>
        NetWorldEventPublisher.ToNetPledgeMemberList(list);

    internal static QuestListNetMsg ToNetQuestList(Fineage.Protocol.QuestListMsg list) =>
        NetWorldEventPublisher.ToNetQuestList(list);
}

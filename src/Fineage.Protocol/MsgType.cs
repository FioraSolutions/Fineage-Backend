namespace Fineage.Protocol;

/// <summary>
/// Fineage wire opcodes. Zone values match <c>tools/zone-server/Wire/MsgType.cs</c>
/// (including combat ids, which this login process does not implement).
/// Login ids sit in the gaps so a client can speak both without a second numbering scheme.
/// </summary>
public enum MsgType : ushort
{
    // Zone C → S
    Hello = 1,
    Auth = 2,
    EnterWorld = 3,
    MoveTo = 4,
    SelectTarget = 5,
    AttackRequest = 6,
    /// <summary>Dev/playtest buff toggle. Fan-out is <see cref="AbnormalStatusUpdate"/>.</summary>
    BuffRequest = 12,
    /// <summary>Authoritative grant into the player's bag. Reply is <see cref="InventoryUpdate"/>.</summary>
    GrantItemRequest = 13,
    /// <summary>Pick up a ground item by object id. Reply is <see cref="InventoryUpdate"/> and AOI <see cref="DeleteObject"/>.</summary>
    PickupRequest = 14,
    /// <summary>
    /// Equip a bag item, or unequip it when that object is already worn.
    /// Body is <see cref="UseItemMsg"/>. See <see cref="InventoryProtocol"/>.
    /// </summary>
    UseItem = 15,
    /// <summary>
    /// Clear one paperdoll index. Body is <see cref="UnequipItemMsg"/>. See <see cref="InventoryProtocol"/>.
    /// </summary>
    UnequipItem = 16,
    /// <summary>
    /// Debug grant into the bag. Off unless <c>FINEAGE_ZONE_ADMIN</c> is set. Body is <see cref="GiveItemMsg"/>.
    /// </summary>
    GiveItem = 17,
    /// <summary>Invite a player to party. See Project store <c>docs/party-java-l2.md</c>.</summary>
    PartyInviteRequest = 18,
    /// <summary>Accept or decline a pending party invite.</summary>
    PartyAnswerJoinRequest = 19,
    /// <summary>Leave the current party.</summary>
    PartyLeaveRequest = 26,
    /// <summary>Leader removes a member by object id.</summary>
    PartyKickRequest = 27,
    /// <summary>Ask a visible player to trade. See <see cref="TradeProtocol"/>.</summary>
    TradeRequest = 28,
    /// <summary>Accept or decline a pending trade ask.</summary>
    TradeAnswerRequest = 29,
    /// <summary>Debug spoil on a living attackable. Off unless <c>FINEAGE_ZONE_ADMIN</c>.</summary>
    AdminSpoilTarget = 30,
    /// <summary>Debug sweeper on a spoiled corpse. Off unless <c>FINEAGE_ZONE_ADMIN</c>.</summary>
    AdminSweepCorpse = 31,
    /// <summary>Create a clan. Body is <see cref="ClanCreateRequestMsg"/>. See <see cref="ClanProtocol"/>.</summary>
    ClanCreateRequest = 32,
    /// <summary>Invite a visible player. Body is <see cref="ClanInviteRequestMsg"/>.</summary>
    ClanInviteRequest = 33,
    /// <summary>Accept or decline a pending clan invite.</summary>
    ClanAnswerJoinRequest = 34,
    /// <summary>Leave the current clan. Empty body. The leader cannot leave.</summary>
    ClanLeaveRequest = 35,
    /// <summary>Leader dismisses a member by object id.</summary>
    ClanKickRequest = 36,
    /// <summary>Leader registers dissolution. Empty body. The clan remains until the dissolve delay elapses.</summary>
    ClanDissolveRequest = 37,
    /// <summary>Leader cancels a pending dissolution. Empty body.</summary>
    ClanCancelDissolveRequest = 38,
    /// <summary>
    /// Select an enchant scroll and open the window. Body is <see cref="EnchantRequestMsg"/>.
    /// Clan uses 32–38. See <see cref="EnchantProtocol"/>.
    /// </summary>
    EnchantRequest = 39,
    /// <summary>Enchant the target with the selected scroll. Body is <see cref="EnchantConfirmMsg"/>.</summary>
    EnchantConfirm = 40,
    /// <summary>Close the enchant window. Body is <see cref="EnchantCancelMsg"/>.</summary>
    EnchantCancel = 41,
    /// <summary>Ask for the quest journal. Empty body. See <see cref="QuestProtocol"/>.</summary>
    RequestQuestList = 42,
    /// <summary>Abort a started quest. Body is <see cref="RequestQuestAbortMsg"/>.</summary>
    RequestQuestAbort = 43,
    /// <summary>Talk to an NPC. Body is <see cref="NpcTalkMsg"/>.</summary>
    NpcTalk = 44,
    /// <summary>Quest HTML bypass. Body is <see cref="QuestEventMsg"/>.</summary>
    QuestEvent = 45,
    /// <summary>Register or withdraw a clan for a castle siege. Body is <see cref="SiegeRegisterRequestMsg"/>.</summary>
    SiegeRegisterRequest = 46,
    /// <summary>Castle owner approves or refuses a defender. Body is <see cref="SiegeDefenderAnswerRequestMsg"/>.</summary>
    SiegeDefenderAnswerRequest = 47,
    /// <summary>List one castle's siege registration. Body is <see cref="SiegeListRequestMsg"/>.</summary>
    SiegeListRequest = 48,
    /// <summary>
    /// Admin/test hook for <c>CaptureCastle(clanId)</c>. Off unless <c>FINEAGE_ZONE_ADMIN</c> is set.
    /// Body is <see cref="AdminCaptureCastleMsg"/>.
    /// </summary>
    AdminCaptureCastle = 49,
    /// <summary>Cast a known skill. Body is <see cref="SkillUseRequestMsg"/>. See <see cref="SkillProtocol"/>.</summary>
    SkillUseRequest = 50,
    /// <summary>Character action panel / hotkey. See <see cref="ActionProtocol"/>.</summary>
    CharacterActionRequest = 51,
    /// <summary>Respawn after player death. See <see cref="DeathProtocol"/>.</summary>
    ReviveRequest = 52,
    /// <summary>Admin/test kill self. Off unless <c>FINEAGE_ZONE_ADMIN</c>. See <see cref="DeathProtocol"/>.</summary>
    AdminKillPlayer = 53,
    /// <summary>Add or update an item on your trade offer. See <see cref="TradeProtocol"/>.</summary>
    TradeAddItemRequest = 54,
    /// <summary>Confirm or cancel the trade window.</summary>
    TradeDoneRequest = 55,
    /// <summary>Drop a bag item onto the ground. Body is <see cref="DropItemRequestMsg"/>.</summary>
    DropItemRequest = 56,
    /// <summary>Olympiad status. Body is empty. See <see cref="OlympiadProtocol"/>.</summary>
    OlympiadStatusRequest = 60,
    /// <summary>Join a classed or non-classed queue. Body is <see cref="OlympiadRegisterRequestMsg"/>.</summary>
    OlympiadRegisterRequest = 61,
    /// <summary>Leave the waiting list. Empty body.</summary>
    OlympiadUnregisterRequest = 62,
    /// <summary>Leave a match. A loss, using the Mobius default or disconnect rule. Empty body.</summary>
    OlympiadLeaveRequest = 63,
    /// <summary>
    /// Admin/test hook for <c>ReportOlympiadResult</c>. Off unless <c>FINEAGE_ZONE_ADMIN</c> is set.
    /// Body is <see cref="AdminReportOlympiadResultMsg"/>.
    /// </summary>
    AdminReportOlympiadResult = 64,
    /// <summary>Seven Signs status snapshot. See <see cref="SevenSignsProtocol"/>.</summary>
    SevenSignsStatusRequest = 90,
    /// <summary>Seven Signs join or seal-stone contribution. See <see cref="SevenSignsProtocol"/>.</summary>
    SevenSignsActionRequest = 91,
    /// <summary>Enter or leave a catacomb or necropolis. See <see cref="DungeonProtocol"/>.</summary>
    DungeonEnterRequest = 92,
    /// <summary>
    /// Boss status query. 92 is dungeon access. See <see cref="BossProtocol"/>.
    /// </summary>
    BossStatusRequest = 93,
    /// <summary>
    /// Admin mark-dead or force-spawn. Off unless <c>FINEAGE_ZONE_ADMIN</c> is set.
    /// See <see cref="BossProtocol"/>.
    /// </summary>
    AdminBossSchedule = 94,
    /// <summary>
    /// NPC HTML bypass. Body is <see cref="BypassRequestMsg"/>.
    /// Mobius <c>RequestBypassToServer</c>. See <see cref="NpcHtmlProtocol"/>.
    /// </summary>
    BypassRequest = 95,
    /// <summary>Buy from the open buylist. Body is <see cref="RequestBuyItemMsg"/>. See <see cref="ShopProtocol"/>.</summary>
    RequestBuyItem = 96,
    /// <summary>Sell bag items to the open merchant. Body is <see cref="RequestSellItemMsg"/>.</summary>
    RequestSellItem = 97,
    /// <summary>Choose one prepared multisell row. Body is <see cref="RequestMultiSellChooseMsg"/>.</summary>
    RequestMultiSellChoose = 98,
    /// <summary>Wear try-on pay. Body is <see cref="RequestPreviewItemMsg"/>.</summary>
    RequestPreviewItem = 99,
    /// <summary>Pick a gatekeeper destination. See <see cref="NpcServiceProtocol"/>.</summary>
    TeleportSelectRequest = 105,
    /// <summary>Deposit lines into the private warehouse.</summary>
    WarehouseDepositRequest = 106,
    /// <summary>Withdraw lines from the private warehouse.</summary>
    WarehouseWithdrawRequest = 107,
    /// <summary>Ask the Newbie Helper for supplemental magic.</summary>
    SupportMagicRequest = 108,
    /// <summary>Ask the Newbie Helper for the Blessing of Protection.</summary>
    GiveBlessingRequest = 109,
    /// <summary>Keepalive from client. Server answers with <see cref="Pong"/>.</summary>
    Ping = 9,
    /// <summary>Zone chat. Fan-out is <see cref="CreatureSay"/>. See <see cref="ChatProtocol"/>.</summary>
    Say = 8,

    // Login C → S. Canonical lobby set; see LobbyProtocol.
    Register = 20,
    CreateCharacter = 21,
    ListCharacters = 22,
    SelectCharacter = 23,
    /// <summary>Mark a roster slot for deletion. See <see cref="LobbyProtocol"/>.</summary>
    DeleteCharacter = 24,
    /// <summary>Clear a pending delete. See <see cref="LobbyProtocol"/>.</summary>
    RestoreCharacter = 25,

    // Zone S → C
    HelloAck = 1001,
    AuthOk = 1002,
    PlayerSpawned = 1003,
    MoveToAck = 1004,
    CharInfo = 1005,
    NpcInfo = 1006,
    DeleteObject = 1007,
    MyTargetSelected = 1008,
    Attack = 1009,
    StatusUpdate = 1010,
    /// <summary>Zone chat fan-out. Not an Interlude opcode. See <see cref="ChatProtocol"/>.</summary>
    CreatureSay = 1012,
    /// <summary>Keepalive reply (echoes <see cref="PingMsg"/> timestamp).</summary>
    Pong = 1013,
    /// <summary>Full inventory on enter world.</summary>
    ItemList = 1014,
    /// <summary>Add, modify, or remove inventory rows.</summary>
    InventoryUpdate = 1015,
    /// <summary>Own character, including paperdoll.</summary>
    UserInfo = 1016,
    /// <summary>Active abnormal effects on a creature.</summary>
    AbnormalStatusUpdate = 1017,
    /// <summary>Ground item entered AOI. Keys match Interlude SpawnItem / client <c>SpawnItemDto</c>.</summary>
    SpawnItem = 1018,
    /// <summary>
    /// Ground item dropped (death loot or bag discard). Includes dropper for client throw FX.
    /// Keys match Interlude DropItem / client <c>DropItemDto</c>.
    /// </summary>
    DropItem = 1019,
    /// <summary>Pending party invite (Interlude AskJoinParty).</summary>
    PartyAskJoin = 1027,
    /// <summary>Invite outcome for the requestor (Interlude JoinParty).</summary>
    PartyJoinResult = 1028,
    /// <summary>Full party roster fan-out (Interlude PartySmallWindowAll snapshot).</summary>
    PartyMemberList = 1029,
    /// <summary>
    /// System line (id, params, plain text). Chat band is 1040–1049.
    /// See <see cref="ChatProtocol"/>. 1041–1049 are reserved.
    /// </summary>
    SystemMessage = 1040,
    /// <summary>Pending clan invite. Clan band is 1050–1059. See <see cref="ClanProtocol"/>.</summary>
    ClanAskJoin = 1050,
    /// <summary>Clan snapshot for online members (Interlude pledge status).</summary>
    PledgeStatusChanged = 1051,
    /// <summary>Full clan member list for online members.</summary>
    PledgeMemberList = 1052,
    /// <summary>Invite outcome for the requestor. 0 declined, any other stored response means accepted.</summary>
    ClanJoinResult = 1053,
    /// <summary>
    /// Enchant roll or cancel. Clan replies use 1050–1059. 1041–1049 stay in the chat band.
    /// See <see cref="EnchantProtocol"/>.
    /// </summary>
    EnchantResult = 1060,
    /// <summary>Quest journal. See <see cref="QuestProtocol"/>. Enchant result stays 1060.</summary>
    QuestList = 1061,
    /// <summary>NPC or quest HTML dialog.</summary>
    QuestDialog = 1062,
    /// <summary>One quest sound name.</summary>
    QuestSound = 1063,
    /// <summary>Castle siege registration and schedule. See <see cref="SiegeProtocol"/>.</summary>
    SiegeInfo = 1064,
    /// <summary>Known skills on enter. See <see cref="SkillProtocol"/>.</summary>
    SkillList = 1065,
    /// <summary>Skill cast fan-out (self + AOI). See <see cref="SkillProtocol"/>.</summary>
    MagicSkillUse = 1066,
    /// <summary>Sit / stand on actor. See <see cref="ActionProtocol"/>.</summary>
    ChangeWaitType = 1067,
    /// <summary>Social gesture on actor. See <see cref="ActionProtocol"/>.</summary>
    SocialAction = 1068,
    /// <summary>Walk / run on actor. See <see cref="ActionProtocol"/>.</summary>
    ChangeMoveType = 1069,
    /// <summary>Olympiad period, points, and queue. See <see cref="OlympiadProtocol"/>.</summary>
    OlympiadStatus = 1070,
    /// <summary>Current match, stadium, and phase.</summary>
    OlympiadMatch = 1071,
    /// <summary>Match points, winner, and gate-pass reward.</summary>
    OlympiadResult = 1072,
    /// <summary>Stadium, fight, or return countdown.</summary>
    OlympiadCountdown = 1073,
    /// <summary>Creature died. See <see cref="DeathProtocol"/>.</summary>
    Die = 1074,
    /// <summary>Creature revived from death state. See <see cref="DeathProtocol"/>.</summary>
    Revive = 1075,
    /// <summary>Instant relocation fan-out. See <see cref="DeathProtocol"/>.</summary>
    TeleportToLocation = 1076,
    /// <summary>Pending trade ask (Interlude TradeRequest). Band 1077–1082; see <see cref="TradeProtocol"/>.</summary>
    TradeAsk = 1077,
    /// <summary>Ask outcome for the requestor.</summary>
    TradeRequestResult = 1078,
    /// <summary>Trade window opened; names the partner.</summary>
    TradeStart = 1079,
    /// <summary>One offer row for self or partner column.</summary>
    TradeOfferUpdate = 1080,
    /// <summary>Confirm flags from this client's view.</summary>
    TradeConfirmState = 1081,
    /// <summary>Trade closed. 1 exchanged, 0 cancelled.</summary>
    TradeFinished = 1082,
    /// <summary>Seven Signs record (SSQStatus analogue). See <see cref="SevenSignsProtocol"/>.</summary>
    SevenSignsStatus = 1090,
    /// <summary>Seven Signs sky tint (SignsSky analogue). See <see cref="SevenSignsProtocol"/>.</summary>
    SevenSignsSky = 1091,
    /// <summary>Catacomb or necropolis teleport result. See <see cref="DungeonProtocol"/>.</summary>
    DungeonEntered = 1092,
    /// <summary>Boss schedule snapshot. 1092 is dungeon access. See <see cref="BossProtocol"/>.</summary>
    BossStatus = 1093,
    /// <summary>
    /// NPC HTML window. Body is <see cref="NpcHtmlMsg"/>.
    /// Quest steps stay on <see cref="QuestDialog"/>. See <see cref="NpcHtmlProtocol"/>.
    /// </summary>
    NpcHtml = 1094,
    /// <summary>Merchant buylist. Body is <see cref="BuyListMsg"/>. See <see cref="ShopProtocol"/>.</summary>
    BuyList = 1095,
    /// <summary>Items the merchant will buy. Body is <see cref="SellListMsg"/>.</summary>
    SellList = 1096,
    /// <summary>Prepared multisell. Body is <see cref="MultiSellListMsg"/>.</summary>
    MultiSellList = 1097,
    /// <summary>Adena, weight, and slots after a shop window or a trade. Body is <see cref="ShopBalanceMsg"/>.</summary>
    ShopBalance = 1098,
    /// <summary>Wear try-on catalog. Body is <see cref="ShopPreviewListMsg"/>.</summary>
    ShopPreviewList = 1100,
    /// <summary>Wear try-on paperdoll overlay. Body is <see cref="ShopPreviewInfoMsg"/>.</summary>
    ShopPreviewInfo = 1101,
    /// <summary>Rolling dice broadcast. Body is <see cref="DiceMsg"/>.</summary>
    Dice = 1110,
    /// <summary>World map from a map item. Body is <see cref="ShowMiniMapMsg"/>.</summary>
    ShowMiniMap = 1111,
    /// <summary>Calculator UI. Body is <see cref="ShowCalculatorMsg"/>.</summary>
    ShowCalculator = 1112,
    /// <summary>Christmas seal UI. Body is <see cref="ShowXMasSealMsg"/>.</summary>
    ShowXMasSeal = 1113,
    /// <summary>Client creates or updates a macro. Body is <see cref="MakeMacroMsg"/>.</summary>
    RequestMakeMacro = 1114,
    /// <summary>Client deletes a macro. Body is <see cref="DeleteMacroMsg"/>.</summary>
    RequestDeleteMacro = 1115,
    /// <summary>Zone → client macro list packet. Body is <see cref="MacroListMsg"/>.</summary>
    MacroList = 1116,
    /// <summary>Client opens party matching / room list. Body is <see cref="PartyMatchConfigMsg"/>.</summary>
    RequestPartyMatchConfig = 1117,
    /// <summary>Client creates or revises a party room. Body is <see cref="PartyMatchListMsg"/>.</summary>
    RequestPartyMatchList = 1118,
    /// <summary>Client joins a listed room. Body is <see cref="PartyMatchDetailRequestMsg"/>.</summary>
    RequestPartyMatchDetail = 1119,
    /// <summary>Zone → client room sheet. Body is <see cref="PartyMatchDetailMsg"/>.</summary>
    PartyMatchDetail = 1120,
    /// <summary>Zone → client room list. Body is <see cref="PartyMatchRoomListMsg"/>.</summary>
    PartyMatchRoomList = 1121,
    /// <summary>Zone → client room member roster. Body is <see cref="PartyRoomMemberListMsg"/>.</summary>
    PartyRoomMemberList = 1122,
    /// <summary>Zone → client room member delta. Body is <see cref="PartyRoomMemberUpdateMsg"/>.</summary>
    PartyRoomMemberUpdate = 1123,
    /// <summary>Zone → client close room UI.</summary>
    PartyRoomClose = 1124,
    /// <summary>Zone → client invite to room. Body is <see cref="PartyRoomAskJoinMsg"/>.</summary>
    PartyRoomAskJoin = 1125,
    /// <summary>Zone → client waiting-room list. Body is <see cref="PartyMatchWaitingRoomMsg"/>.</summary>
    PartyMatchWaitingRoom = 1126,
    /// <summary>Client opens the community board. Body is <see cref="ShowBoardRequestMsg"/>.</summary>
    RequestShowBoard = 1127,
    /// <summary>Client posts a community-board form. Body is <see cref="BBSwriteMsg"/>.</summary>
    RequestBBSwrite = 1128,
    /// <summary>Zone → client community board HTML. Body is <see cref="ShowBoardMsg"/>.</summary>
    ShowBoard = 1129,
    /// <summary>Client opens a petition. Body is <see cref="PetitionRequestMsg"/>.</summary>
    RequestPetition = 1130,
    /// <summary>Client cancels a pending petition.</summary>
    RequestPetitionCancel = 1131,
    /// <summary>Hero writes the monument inscription. Body is <see cref="WriteHeroWordsMsg"/>.</summary>
    RequestWriteHeroWords = 1132,
    /// <summary>Client redeems a PC Cafe coupon. Body is <see cref="PCCafeCouponUseMsg"/>.</summary>
    RequestPCCafeCouponUse = 1134,
    /// <summary>Zone → client PC Cafe point balance. Body is <see cref="PcCafePointInfoMsg"/>.</summary>
    ExPCCafePointInfo = 1135,
    /// <summary>Zone → client bag / warehouse slot caps (<see cref="Fineage.Net.Contract.ExStorageMaxCountNetMsg"/>).</summary>
    ExStorageMaxCount = 1136,
    /// <summary>Zone → client owned clan skills (<see cref="Fineage.Net.Contract.PledgeSkillListNetMsg"/>).</summary>
    PledgeSkillList = 1137,
    /// <summary>Gatekeeper destinations. See <see cref="NpcServiceProtocol"/>.</summary>
    TeleportList = 1105,
    /// <summary>Items the player may deposit, plus the fee and slot counts.</summary>
    WarehouseDepositList = 1106,
    /// <summary>Private warehouse contents.</summary>
    WarehouseWithdrawList = 1107,
    /// <summary>Supplemental magic that was applied.</summary>
    NewbieBuffResult = 1108,
    /// <summary>Blessing of Protection result.</summary>
    BlessingResult = 1109,
    /// <summary>Cursed blade ids in the world (<see cref="CursedWeaponProtocol.ListOpcode"/>).</summary>
    CursedWeaponList = 1102,
    /// <summary>Cursed blade map pins (<see cref="CursedWeaponProtocol.LocationOpcode"/>).</summary>
    CursedWeaponLocation = 1103,

    // Login S → C. Canonical lobby set; see LobbyProtocol.
    RegisterOk = 1020,
    CharacterCreated = 1021,
    CharacterList = 1022,
    Handoff = 1023,
    LoginOk = 1024,
    /// <summary>Delete accepted. A fresh <see cref="CharacterList"/> follows.</summary>
    CharacterDeleted = 1025,
    /// <summary>Delete rejected. The roster is not resent.</summary>
    CharacterDeleteFailed = 1026,

    Error = 1099
}

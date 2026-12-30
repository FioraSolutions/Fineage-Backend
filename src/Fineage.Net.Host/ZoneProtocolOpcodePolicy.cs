using Fineage.Net.Contract;

namespace Fineage.Net.Host;

/// <summary>Client opcode admission for the Zone TCP dispatcher (#1314).</summary>
public static class ZoneProtocolOpcodePolicy
{
    // Declared before Table: Build() reads this array during static initialization.
    static readonly ushort[] InWorldOpcodes =
    [
            NetOpcode.Appearing,
            NetOpcode.AdminBossSchedule,
            NetOpcode.AdminCaptureCastle,
            NetOpcode.AdminReportOlympiadResult,
            NetOpcode.AttackRequest,
            NetOpcode.AugmentCancelWindow,
            NetOpcode.AugmentConfirmGem,
            NetOpcode.AugmentConfirmRefiner,
            NetOpcode.AugmentConfirmTarget,
            NetOpcode.AugmentRefine,
            NetOpcode.AugmentRefineCancel,
            NetOpcode.BlockRequest,
            NetOpcode.BossStatusRequest,
            NetOpcode.BypassRequest,
            NetOpcode.BypassUserCmd,
            NetOpcode.CastleCommand,
            NetOpcode.ClanAnswerJoinRequest,
            NetOpcode.ClanCancelDissolveRequest,
            NetOpcode.ClanCreateRequest,
            NetOpcode.ClanDissolveRequest,
            NetOpcode.ClanInviteRequest,
            NetOpcode.ClanKickRequest,
            NetOpcode.ClanLeaveRequest,
            NetOpcode.CommandChannelAcceptRequest,
            NetOpcode.CommandChannelAskRequest,
            NetOpcode.CommandChannelOustRequest,
            NetOpcode.DestroyItemRequest,
            NetOpcode.DropItemRequest,
            NetOpcode.DuelCommand,
            NetOpcode.DungeonEnterRequest,
            NetOpcode.EnchantCancel,
            NetOpcode.EnchantConfirm,
            NetOpcode.EnchantRequest,
            NetOpcode.FriendAnswer,
            NetOpcode.FriendDelete,
            NetOpcode.FriendInvite,
            NetOpcode.FriendListRequest,
            NetOpcode.ManorCommand,
            NetOpcode.MoveInput,
            NetOpcode.NpcTalk,
            NetOpcode.OlympiadLeaveRequest,
            NetOpcode.OlympiadRegisterRequest,
            NetOpcode.OlympiadStatusRequest,
            NetOpcode.OlympiadUnregisterRequest,
            NetOpcode.PackageSendRequest,
            NetOpcode.PackageSendableListRequest,
            NetOpcode.PartyAnswerJoinRequest,
            NetOpcode.PartyChangeLeaderRequest,
            NetOpcode.PartyInviteRequest,
            NetOpcode.PartyKickRequest,
            NetOpcode.PartyLeaveRequest,
            NetOpcode.Ping,
            NetOpcode.PickupRequest,
            NetOpcode.PledgeCommand,
            NetOpcode.PrivateStoreBuy,
            NetOpcode.PrivateStoreListRequest,
            NetOpcode.PrivateStoreQuit,
            NetOpcode.PrivateStoreSellTo,
            NetOpcode.RecipeBookDestroy,
            NetOpcode.RecipeBookOpen,
            NetOpcode.RecipeMakeSelf,
            NetOpcode.RecipeShopMakeInfo,
            NetOpcode.RecipeShopMakeItem,
            NetOpcode.RequestAcquireSkill,
            NetOpcode.RequestAcquireSkillInfo,
            NetOpcode.RequestActionUse,
            NetOpcode.RequestAutoSoulShot,
            NetOpcode.RequestBBSwrite,
            NetOpcode.RequestBuyItem,
            NetOpcode.RequestChangePetName,
            NetOpcode.RequestCrystallizeItem,
            NetOpcode.RequestDeleteMacro,
            NetOpcode.RequestEnchantSkill,
            NetOpcode.RequestEnchantSkillInfo,
            NetOpcode.RequestItemList,
            NetOpcode.RequestMakeMacro,
            NetOpcode.RequestMultiSellChoose,
            NetOpcode.RequestPCCafeCouponUse,
            NetOpcode.RequestPartyMatchConfig,
            NetOpcode.RequestPartyMatchDetail,
            NetOpcode.RequestPartyMatchList,
            NetOpcode.RequestPartyMatchWaitingExit,
            NetOpcode.RequestPartyMatchWaitingList,
            NetOpcode.RequestPartyRoomAnswerJoin,
            NetOpcode.RequestPartyRoomAskJoin,
            NetOpcode.RequestPartyRoomDismiss,
            NetOpcode.RequestPartyRoomOust,
            NetOpcode.RequestPartyRoomWithdraw,
            NetOpcode.RequestPetition,
            NetOpcode.RequestPetitionCancel,
            NetOpcode.RequestPreviewItem,
            NetOpcode.RequestQuestAbort,
            NetOpcode.RequestQuestList,
            NetOpcode.RequestSellItem,
            NetOpcode.RequestShortCutDel,
            NetOpcode.RequestShortCutReg,
            NetOpcode.RequestShowBoard,
            NetOpcode.RequestTutorialClientEvent,
            NetOpcode.RequestTutorialLinkHtml,
            NetOpcode.RequestTutorialPassCmdToServer,
            NetOpcode.RequestTutorialQuestionMark,
            NetOpcode.RequestWriteHeroWords,
            NetOpcode.ReviveRequest,
            NetOpcode.Say,
            NetOpcode.SelectTarget,
            NetOpcode.SetPrivateStoreBuy,
            NetOpcode.SetPrivateStoreSell,
            NetOpcode.SetRecipeShop,
            NetOpcode.SevenSignsActionRequest,
            NetOpcode.SevenSignsStatusRequest,
            NetOpcode.SiegeDefenderAnswerRequest,
            NetOpcode.SiegeListRequest,
            NetOpcode.SiegeRegisterRequest,
            NetOpcode.StopMove,
            NetOpcode.SummonCommand,
            NetOpcode.TargetCancelRequest,
            NetOpcode.TeleportToLocation,
            NetOpcode.TradeAddItemRequest,
            NetOpcode.TradeAnswerRequest,
            NetOpcode.TradeDoneRequest,
            NetOpcode.TradeRequest,
            NetOpcode.UnequipItem,
            NetOpcode.UseItem,
            NetOpcode.UseSkill,
            NetOpcode.ValidatePosition,
            NetOpcode.WarehouseDepositRequest,
            NetOpcode.WarehouseWithdrawRequest,
            NetOpcode.WeddingEngageAnswer,
    ];

    static readonly IReadOnlyDictionary<ushort, ProtocolOpcodeAdmission> Table = Build();

    public static IReadOnlyDictionary<ushort, ProtocolOpcodeAdmission> Admissions => Table;

    public static bool TryGetAdmission(ushort opcode, out ProtocolOpcodeAdmission admission) =>
        Table.TryGetValue(opcode, out admission);

    static Dictionary<ushort, ProtocolOpcodeAdmission> Build()
    {
        var zoneAuth = new ProtocolOpcodeAdmission(
            ProtocolSessionState.Connected | ProtocolSessionState.Authenticated | ProtocolSessionState.CharacterSelected,
            ProtocolConnectedHelloPhase.RequireHelloComplete);
        var lobbyAuthenticated = new ProtocolOpcodeAdmission(ProtocolSessionState.Authenticated);
        var selectCharacter = new ProtocolOpcodeAdmission(
            ProtocolSessionState.Authenticated | ProtocolSessionState.CharacterSelected);

        var table = new Dictionary<ushort, ProtocolOpcodeAdmission>
        {
            [NetOpcode.Hello] = new(
                ProtocolSessionState.Connected,
                ProtocolConnectedHelloPhase.RequireHelloIncomplete),
            [NetOpcode.ZoneAuth] = zoneAuth,
            [NetOpcode.EnterWorld] = new(ProtocolSessionState.CharacterSelected),
            [NetOpcode.RequestRestart] = new(ProtocolSessionState.InWorld),
            [NetOpcode.ListCharacters] = lobbyAuthenticated,
            [NetOpcode.CreateCharacter] = lobbyAuthenticated,
            [NetOpcode.DeleteCharacter] = lobbyAuthenticated,
            [NetOpcode.RestoreCharacter] = lobbyAuthenticated,
            [NetOpcode.SelectCharacter] = selectCharacter,
        };

        var inWorld = new ProtocolOpcodeAdmission(ProtocolSessionState.InWorld);
        foreach (ushort opcode in InWorldOpcodes)
            table[opcode] = inWorld;

        // RTT keepalive is valid in the character lobby as well as in-world (#2915).
        table[NetOpcode.Ping] = new ProtocolOpcodeAdmission(
            ProtocolSessionState.Authenticated | ProtocolSessionState.CharacterSelected | ProtocolSessionState.InWorld);

        return table;
    }
}

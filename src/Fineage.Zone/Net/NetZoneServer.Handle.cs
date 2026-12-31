using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using NetReject = Fineage.Net.Contract.RejectMsg;
namespace Fineage.Zone.Net;

public sealed partial class NetZoneServer
{
    public async Task HandleAsync(NetConnection conn, CancellationToken ct)
    {
        var zoneSession = new ZoneSession();
        EntityId self = default;
        int registeredObjectId = 0;

        // Same read-loop guards the V2 listener had: a silent client and a flooding client both
        // close instead of occupying a slot forever. Touch on every frame, gate on the fixed window.
        using var idle = new SessionIdleWatchdog(ct, _idleTimeout, _time);
        var rate = new MessageRateGate(_maxMessagesPerSecond);
        var pingRate = new PingRateGate();
        var appearingRate = new AppearingRateGate();
        var economyRate = new EconomyOpcodeRateGate();

        try
        {
            await foreach (var envelope in conn.Inbox.ReadAllAsync(idle.Token).ConfigureAwait(false))
            {
                bool isPing = envelope.Opcode == NetOpcode.Ping;
                bool isNegotiatedPing = isPing && (conn.FeatureFlags & ProtocolCapabilities.FeaturePing) != 0;

                if (!isNegotiatedPing && !rate.TryConsume())
                {
                    string? rateAccount = zoneSession.Bound ? zoneSession.Account : null;
                    SecurityEventLog.Write(
                        SecurityEvent.MessageRateLimited(SecurityEventSurfaces.ZoneTcp, conn.RemoteEndPoint, rateAccount));
                    await RejectAsync(conn, "rate_limit", "Too many messages per second.", idle.Token, rateAccount)
                        .ConfigureAwait(false);
                    break;
                }

                if (!isPing
                    && zoneSession.Bound
                    && economyRate.IsEconomyOpcode(envelope.Opcode)
                    && !economyRate.TryConsume(envelope.Opcode))
                {
                    SecurityEventLog.Write(
                        SecurityEvent.MessageRateLimited(SecurityEventSurfaces.ZoneTcp, conn.RemoteEndPoint, zoneSession.Account));
                    await RejectAsync(
                            conn,
                            "rate_limit",
                            "Too many economy commands per second.",
                            idle.Token,
                            zoneSession.Account)
                        .ConfigureAwait(false);
                    break;
                }

                // Gameplay/session idle deadline: any authenticated frame except Ping resets the 1800s watchdog.
                // Ping is RTT telemetry only — an AFK client cannot hold a slot forever with keepalive alone.
                if (!isPing && conn.TransportAuthenticated)
                    idle.Touch();
                if (CombatTrace.Enabled)
                    NetPacketTrace.Inbound(zoneSession.ObjectId, envelope);
                try
                {
                    if (!ProtocolStateGate.TryAdmit(ProtocolEndpoint.Zone, envelope.Opcode, conn, out string gateCode, out string gateMessage))
                    {
                        await RejectAsync(conn, gateCode, gateMessage, idle.Token).ConfigureAwait(false);
                        await conn.EndSessionForProtocolViolationAfterFlushAsync(gateMessage, idle.Token).ConfigureAwait(false);
                        break;
                    }

                    if (zoneSession.DisconnectAfterOwnershipLost)
                    {
                        zoneSession.DisconnectAfterOwnershipLost = false;
                        await ProtocolSessionViolation.RejectAndDisconnectAsync(
                                conn,
                                RejectAsync,
                                "ownership_lost",
                                ZoneEnterFailure.ClientMessage(zoneSession),
                                ct)
                            .ConfigureAwait(false);
                        break;
                    }

                    switch (envelope.Opcode)
                    {
                        case NetOpcode.Ping:
                            await OnPingAsync(conn, envelope, pingRate, idle.Token).ConfigureAwait(false);
                            break;
                        case NetOpcode.Hello:
                            await _session.OnHelloAsync(conn, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ZoneAuth:
                            self = await _session.OnAuthAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            if (self.Value != 0 && zoneSession.Bound)
                            {
                                if (registeredObjectId != 0 && registeredObjectId != zoneSession.ObjectId)
                                    _presence.Unregister(registeredObjectId, conn);
                                conn.SetPeerLabel($"account={zoneSession.Account} char={zoneSession.Name}");
                                _presence.Register(zoneSession.ObjectId, conn, self);
                                registeredObjectId = zoneSession.ObjectId;
                            }

                            if (conn.TransportAuthenticated)
                                idle.Touch();

                            break;
                        case NetOpcode.EnterWorld:
                            await _session.OnEnterAsync(conn, zoneSession, self, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestRestart:
                            {
                                RestartSessionOutcome restart = await _session
                                    .OnRestartAsync(conn, zoneSession, self, registeredObjectId, ct)
                                    .ConfigureAwait(false);
                                if (restart == RestartSessionOutcome.LeftToLobby)
                                {
                                    registeredObjectId = 0;
                                    self = default;
                                }

                                break;
                            }
                        case NetOpcode.ListCharacters:
                            await _session.OnListAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.CreateCharacter:
                            await _session.OnCreateAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SelectCharacter:
                            await _session.OnSelectAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.DeleteCharacter:
                            await _session.OnDeleteAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RestoreCharacter:
                            await _session.OnRestoreAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.MoveInput:
                            await _movement.OnMoveAsync(conn, zoneSession, self, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SelectTarget:
                            await _combat.OnSelectTargetAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.TeleportToLocation:
                            await _combat.OnLoadTestTeleportAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.TargetCancelRequest:
                            await _combat.OnTargetCancelAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AttackRequest:
                            await _combat.OnAttackAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PickupRequest:
                            await _inventoryActions.OnPickupAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.DropItemRequest:
                            await _inventoryActions.OnDropAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.DestroyItemRequest:
                            await _inventoryActions.OnDestroyAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestCrystallizeItem:
                            await _inventoryActions.OnCrystallizeAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestItemList:
                            await _inventoryActions.OnRequestItemListAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.UseItem:
                            await _inventoryActions.OnUseItemAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.UnequipItem:
                            await _inventoryActions.OnUnequipAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.Say:
                            await _chat.OnSayAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.UseSkill:
                            await _combat.OnUseSkillAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ReviveRequest:
                            await _characterActions.OnReviveAsync(conn, zoneSession, self, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestAcquireSkillInfo:
                            await _skillLearn.OnAcquireAsync(conn, zoneSession, envelope, informing: true, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestAcquireSkill:
                            await _skillLearn.OnAcquireAsync(conn, zoneSession, envelope, informing: false, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestEnchantSkillInfo:
                            await _skillEnchant.OnInfoAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestEnchantSkill:
                            await _skillEnchant.OnEnchantAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.EnchantRequest:
                            await _enchant.OnRequestAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.EnchantConfirm:
                            await _enchant.OnConfirmAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.EnchantCancel:
                            await _enchant.OnCancelAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AugmentConfirmTarget:
                            await _augment.OnConfirmTargetAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AugmentConfirmRefiner:
                            await _augment.OnConfirmRefinerAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AugmentConfirmGem:
                            await _augment.OnConfirmGemAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AugmentRefine:
                            await _augment.OnRefineAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AugmentRefineCancel:
                            await _augment.OnRefineCancelAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AugmentCancelWindow:
                            await _augment.OnCancelWindowAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ClanCreateRequest:
                            await _clan.OnCreateAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ClanInviteRequest:
                            await _clan.OnInviteAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ClanAnswerJoinRequest:
                            await _clan.OnAnswerAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ClanLeaveRequest:
                            await _clan.OnLeaveAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ClanKickRequest:
                            await _clan.OnKickAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ClanDissolveRequest:
                            await _clan.OnDissolveAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ClanCancelDissolveRequest:
                            await _clan.OnCancelDissolveAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PledgeCommand:
                            await _clan.OnPledgeCommandAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.CastleCommand:
                            await _clan.OnCastleCommandAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ManorCommand:
                            await _clan.OnManorCommandAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SummonCommand:
                            await _clan.OnSummonCommandAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.DuelCommand:
                            await _clan.OnDuelCommandAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.NpcTalk:
                            await _npcTalk.OnTalkAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.BypassRequest:
                            await _characterActions.OnBypassAsync(conn, zoneSession, self, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestBuyItem:
                            await _shop.OnBuyAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestSellItem:
                            await _shop.OnSellAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestMultiSellChoose:
                            await _shop.OnMultiSellAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPreviewItem:
                            await _shop.OnPreviewAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.WarehouseDepositRequest:
                            await _warehouse.OnDepositAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.WarehouseWithdrawRequest:
                            await _warehouse.OnWithdrawAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PackageSendableListRequest:
                            await _freight.OnSendableListAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PackageSendRequest:
                            await _freight.OnSendAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestQuestList:
                            await _quests.OnListAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestQuestAbort:
                            await _quests.OnAbortAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestTutorialLinkHtml:
                        case NetOpcode.RequestTutorialPassCmdToServer:
                        case NetOpcode.RequestTutorialQuestionMark:
                        case NetOpcode.RequestTutorialClientEvent:
                            await _quests.OnTutorialAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PartyInviteRequest:
                            await _party.OnInviteAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PartyAnswerJoinRequest:
                            await _party.OnAnswerAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PartyLeaveRequest:
                            await _party.OnLeaveAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PartyKickRequest:
                            await _party.OnKickAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PartyChangeLeaderRequest:
                            await _party.OnChangeLeaderAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.CommandChannelAskRequest:
                            await _commandChannel.OnAskAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.CommandChannelAcceptRequest:
                            await _commandChannel.OnAcceptAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.CommandChannelOustRequest:
                            await _commandChannel.OnOustAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyMatchConfig:
                            await _partyMatch.OnConfigAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyMatchList:
                            await _partyMatch.OnListAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyMatchDetail:
                            await _partyMatch.OnDetailAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyRoomDismiss:
                            await _partyMatch.OnDismissAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyRoomWithdraw:
                            await _partyMatch.OnWithdrawAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyRoomOust:
                            await _partyMatch.OnOustAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyRoomAskJoin:
                            await _partyMatch.OnAskJoinAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyRoomAnswerJoin:
                            await _partyMatch.OnAnswerJoinAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyMatchWaitingList:
                            await _partyMatch.OnWaitingListAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPartyMatchWaitingExit:
                            await _partyMatch.OnWaitingExitAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestShowBoard:
                            await _communityBoard.OnShowBoardAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestBBSwrite:
                            await _communityBoard.OnBBSwriteAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPetition:
                            await _petition.OnPetitionAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPetitionCancel:
                            await _petition.OnCancelAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.TradeRequest:
                            await _trade.OnRequestAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.TradeAnswerRequest:
                            await _trade.OnAnswerAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.TradeAddItemRequest:
                            await _trade.OnAddItemAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.TradeDoneRequest:
                            await _trade.OnDoneAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.ValidatePosition:
                            await _movement.OnValidatePositionAsync(conn, zoneSession, self, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.Appearing:
                            await _movement.OnAppearingAsync(conn, zoneSession, envelope, appearingRate, idle.Token)
                                .ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestActionUse:
                            await _shortcutActions.OnActionUseAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestAutoSoulShot:
                            await _shortcutActions.OnAutoSoulShotAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestShortCutReg:
                            await _shortcutActions.OnShortCutRegAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestShortCutDel:
                            await _shortcutActions.OnShortCutDelAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestMakeMacro:
                            await _shortcutActions.OnMakeMacroAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestDeleteMacro:
                            await _shortcutActions.OnDeleteMacroAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.BossStatusRequest:
                            await _worldEvents.OnBossStatusAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AdminBossSchedule:
                            await _worldEvents.OnAdminBossAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SiegeListRequest:
                            await _worldEvents.OnSiegeListAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SiegeRegisterRequest:
                            await _worldEvents.OnSiegeRegisterAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SiegeDefenderAnswerRequest:
                            await _worldEvents.OnSiegeAnswerAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AdminCaptureCastle:
                            await _worldEvents.OnAdminCaptureCastleAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.OlympiadStatusRequest:
                            await _worldEvents.OnOlympiadStatusAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.OlympiadRegisterRequest:
                            await _worldEvents.OnOlympiadRegisterAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.OlympiadUnregisterRequest:
                            await _worldEvents.OnOlympiadUnregisterAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.OlympiadLeaveRequest:
                            await _worldEvents.OnOlympiadLeaveAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestWriteHeroWords:
                            await _worldEvents.OnWriteHeroWordsAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestPCCafeCouponUse:
                            await _worldEvents.OnPCCafeCouponUseAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.AdminReportOlympiadResult:
                            await _worldEvents.OnAdminReportOlympiadAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SevenSignsStatusRequest:
                            await _worldEvents.OnSevenSignsStatusAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SevenSignsActionRequest:
                            await _worldEvents.OnSevenSignsActionAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.DungeonEnterRequest:
                            await _worldEvents.OnDungeonAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SetPrivateStoreSell:
                            await _privateStore.OnSetSellAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PrivateStoreQuit:
                            await _privateStore.OnQuitAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PrivateStoreListRequest:
                            await _privateStore.OnListAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PrivateStoreBuy:
                            await _privateStore.OnBuyAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SetPrivateStoreBuy:
                            await _privateStore.OnSetBuyAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.PrivateStoreSellTo:
                            await _privateStore.OnSellToAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RecipeBookOpen:
                            await _recipes.OnBookOpenAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.BypassUserCmd:
                            await _userCommands.OnBypassAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RecipeMakeSelf:
                            await _recipes.OnMakeSelfAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RecipeBookDestroy:
                            await _recipes.OnBookDestroyAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RequestChangePetName:
                            await _clan.OnChangePetNameAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.SetRecipeShop:
                            await _recipes.OnSetShopAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RecipeShopMakeInfo:
                            await _recipes.OnShopMakeInfoAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.RecipeShopMakeItem:
                            await _recipes.OnShopMakeItemAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.FriendInvite:
                            await _friends.OnInviteAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.FriendAnswer:
                            await _friends.OnAnswerAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.WeddingEngageAnswer:
                            await _wedding.OnEngageAnswerAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.FriendListRequest:
                            await _friends.OnListRequestAsync(conn, zoneSession, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.FriendDelete:
                            await _friends.OnDeleteAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.BlockRequest:
                            await _friends.OnBlockAsync(conn, zoneSession, envelope, ct).ConfigureAwait(false);
                            break;
                        case NetOpcode.StopMove:
                            await _movement.OnStopMoveAsync(conn, zoneSession, self, envelope, ct).ConfigureAwait(false);
                            break;
                        default:
                            await RejectAsync(
                                    conn,
                                    "unknown_opcode",
                                    NetOpcodeTable.DescribeUnknown(envelope.Opcode),
                                    ct,
                                    zoneSession.Bound ? zoneSession.Account : null)
                                .ConfigureAwait(false);
                            await conn.EndSessionForProtocolViolationAfterFlushAsync(
                                NetOpcodeTable.DescribeUnknown(envelope.Opcode),
                                ct).ConfigureAwait(false);
                            break;
                    }
                }
                catch (ZoneIngressRefusal ex) when (ex.Coalesced)
                {
                    // The latest movement command is still queued. Nothing to send for the one it replaced.
                }
                catch (ZoneIngressRefusal ex)
                {
                    ZoneLog.Warn(
                        $"command refused session={zoneSession.WireSessionId} opcode={NetOpcodeTable.Format(envelope.Opcode)}: {ex.Reason}");
                    await RejectAsync(
                            conn,
                            "ingress_refused",
                            "Command was not applied.",
                            ct,
                            zoneSession.Bound ? zoneSession.Account : null)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ZoneLog.Info($"handler_error session={zoneSession.WireSessionId} opcode={NetOpcodeTable.Format(envelope.Opcode)}: {ex}");
                    await RejectAsync(
                            conn,
                            "handler_error",
                            "An internal error occurred.",
                            ct,
                            zoneSession.Bound ? zoneSession.Account : null)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            await _session.LeaveAsync(zoneSession, self, registeredObjectId, conn).ConfigureAwait(false);
        }
    }

    async Task OnPingAsync(NetConnection conn, PacketEnvelope envelope, PingRateGate pingRate, CancellationToken ct)
    {
        if ((conn.FeatureFlags & ProtocolCapabilities.FeaturePing) == 0)
            return;

        if (!pingRate.TryConsume())
            return;

        Fineage.Net.Contract.PingMsg ping;
        try
        {
            ping = NetCodec.DecodePing(envelope.Payload);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ZoneLog.Info($"handler_error session={conn.ConnectionId} opcode={NetOpcodeTable.Format(NetOpcode.Ping)}: {ex}");
            await RejectAsync(conn, "handler_error", "An internal error occurred.", ct).ConfigureAwait(false);
            return;
        }

        await conn.SendAsync(
            NetOpcode.Pong,
            NetCodec.EncodePong(new Fineage.Net.Contract.PongMsg { Nonce = ping.Nonce, ClientTimestamp = ping.ClientTimestamp }),
            ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The one way a zone handler refuses a client packet: the reject counter, a log line with the code and reason,
    /// and the <c>Reject</c> frame the client shows. A rejection is never only a counter.
    /// </summary>
    static Task RejectAsync(NetConnection conn, string code, string message, CancellationToken ct) =>
        RejectAsync(conn, code, message, ct, account: null);

    static Task RejectAsync(NetConnection conn, string code, string message, CancellationToken ct, string? account)
    {
        NetTelemetry.PacketRejected("zone");
        SecurityEventLog.Write(
            SecurityEvent.ProtocolRejected(SecurityEventSurfaces.ZoneTcp, conn.RemoteEndPoint, account, code));
        ZoneLog.Warn($"reject conn={conn.ConnectionId} code={code}: {message}");
        return conn.SendAsync(NetOpcode.Reject, NetCodec.EncodeReject(new NetReject { Code = code, Message = message }), ct: ct);
    }
}

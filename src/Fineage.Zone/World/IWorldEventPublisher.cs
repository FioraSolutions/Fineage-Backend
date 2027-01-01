using Fineage.Accounts;

namespace Fineage.Zone.World;

/// <summary>
/// World sim → presence/domain event fanout for sim ticks (NPC chase, attacks, vitals, die/drop).
/// Lives in World so the sim does not take a Net-namespace type (#353 domain events).
/// Player enter/move knownlist diffs stay in <c>NetZoneServer</c>; encoding stays on the Net implementer.
/// </summary>
interface IWorldEventPublisher
{
    void FanoutMoveState(
        IReadOnlyList<int> watcherObjectIds,
        int moverObjectId,
        uint moverGeneration,
        int originX,
        int originY,
        int originZ,
        int destX,
        int destY,
        int destZ,
        bool running);

    /// <summary>
    /// Knownlist changed for <paramref name="selfObjectId"/> during a sim tick (timed move AOI refresh):
    /// EntitySpawn/DropItem for <paramref name="added"/>, EntityDespawn for <paramref name="removed"/>, both directions for players,
    /// plus MoveState for whichever side is mid-run so the newcomer is seen moving, not standing.
    /// Called on the simulation thread.
    /// </summary>
    void FanoutKnownlistDiff(int selfObjectId, IReadOnlyList<int> added, IReadOnlyList<int> removed);

    /// <summary>
    /// <see cref="FanoutKnownlistDiff"/> in two halves: the frames are built from world state now (on the simulation
    /// thread) and the returned send touches no world state, so it can run on another thread.
    /// </summary>
    PreparedFanout PrepareKnownlistDiff(int selfObjectId, IReadOnlyList<int> added, IReadOnlyList<int> removed);

    /// <summary><see cref="FanoutCharInfo"/> in two halves, like <see cref="PrepareKnownlistDiff"/>.</summary>
    Action PrepareCharInfo(IReadOnlyList<int> watcherObjectIds, int objectId);

    /// <summary>Mobius ChangeMoveType (gait + effective speeds) for <paramref name="moverObjectId"/>. Called on the simulation thread.</summary>
    void FanoutChangeMoveType(IReadOnlyList<int> watcherObjectIds, int moverObjectId, uint moverGeneration, bool running, float runSpeed, float walkSpeed, bool inWater);

    /// <summary>
    /// Mobius <c>StopRotation</c> (also the tail of <c>StartRotation</c>): the pawn now faces <paramref name="heading"/>.
    /// Sent as PositionCorrection because the Net contract has no dedicated rotation opcode and the client already
    /// applies X/Y/Z/heading from it. Called on the simulation thread.
    /// </summary>
    void FanoutPositionCorrection(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration, int x, int y, int z, int heading);

    /// <summary>
    /// Mobius EtcStatusUpdate (weight penalty level, grade-penalty flag, force charges) to the owner.
    /// Called on the simulation thread.
    /// </summary>
    void FanoutEtcStatusUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.EtcStatusUpdateMsg status);

    /// <summary>Mobius AutoAttackStart (<paramref name="inStance"/>) / AutoAttackStop for <paramref name="objectId"/>. Called on the simulation thread.</summary>
    void FanoutAttackStance(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration, bool inStance);

    /// <summary>Mobius ExAutoSoulShot: auto use of shot <paramref name="itemId"/> is now on/off. Called on the simulation thread.</summary>
    void FanoutAutoSoulShot(IReadOnlyList<int> watcherObjectIds, int itemId, bool enabled);

    /// <summary>Mobius UserInfo to the owner (status window sheet + own paperdoll). Called on the simulation thread.</summary>
    void FanoutUserInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.UserInfoMsg info);

    /// <summary>Mobius CharInfo refresh (paperdoll changed) of player <paramref name="objectId"/> to knownlist players. Called on the simulation thread.</summary>
    void FanoutCharInfo(IReadOnlyList<int> watcherObjectIds, int objectId);

    void FanoutAttackState(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.AttackMsg attack);

    /// <summary>Mobius StatusUpdate to watchers. Called on the simulation thread.</summary>
    void FanoutStatusUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.StatusUpdateMsg status);

    /// <summary>Mobius Die packet for <paramref name="objectId"/> (killer may be 0). Called on the simulation thread.</summary>
    /// <param name="restartFlags">Optional <see cref="Fineage.Net.Contract.EntityDieMsg"/> restart buttons (castle / siege HQ).</param>
    void FanoutDie(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration, int killerObjectId, int restartFlags = 0);

    /// <summary>Mobius DropItem (ground spawn with dropper FX). Called on the simulation thread.</summary>
    void FanoutDropItem(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.DropItemMsg drop);

    /// <summary>Mobius DeleteObject for <paramref name="objectId"/>. Called on the simulation thread.</summary>
    void FanoutEntityDespawn(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration);

    /// <summary>
    /// Mobius <c>GetItem</c> (Item.java:249 <c>pickupMe</c>: <c>creature.broadcastPacket(new GetItem(this, creature.getObjectId()))</c>):
    /// <paramref name="pickerObjectId"/> picked up ground item <paramref name="itemObjectId"/> at x/y/z. Sent before the despawn.
    /// </summary>
    void FanoutGetItem(IReadOnlyList<int> watcherObjectIds, int pickerObjectId, int itemObjectId, int x, int y, int z);

    /// <summary>Mobius InventoryUpdate to watchers. Called on the simulation thread.</summary>
    void FanoutInventoryUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.InventoryUpdateMsg update);

    /// <summary>Full ItemList resync. Called on the simulation thread after a gap or <c>RequestItemList</c>.</summary>
    void FanoutItemList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ItemListMsg list);

    /// <summary>Mobius CreatureSay to watchers. Called on the simulation thread.</summary>
    void FanoutCreatureSay(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.CreatureSayMsg say);

    /// <summary>Mobius SystemMessage to watchers. Called on the simulation thread.</summary>
    void FanoutSystemMessage(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.SystemMessageMsg message);

    /// <summary>Mobius MagicSkillUse to watchers. Called on the simulation thread.</summary>
    void FanoutMagicSkillUse(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.MagicSkillUseMsg cast);

    /// <summary>Mobius Revive for <paramref name="objectId"/>. Called on the simulation thread.</summary>
    void FanoutRevive(IReadOnlyList<int> watcherObjectIds, int objectId);

    /// <summary>Mobius TeleportToLocation for <paramref name="objectId"/>. Called on the simulation thread.</summary>
    void FanoutTeleportToLocation(IReadOnlyList<int> watcherObjectIds, int objectId, int x, int y, int z, int heading);

    void FanoutPlayerStats(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PlayerStatsMsg stats);

    /// <summary>Mobius AbnormalStatusUpdate to watchers. Called on the simulation thread.</summary>
    void FanoutAbnormalStatusUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.AbnormalStatusUpdateMsg update);

    /// <summary>Mobius NpcHtmlMessage to watchers. Called on the simulation thread.</summary>
    void FanoutNpcHtml(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.NpcHtmlMsg html);

    void FanoutBuyList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.BuyListMsg list);

    void FanoutSellList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.SellListMsg list);

    void FanoutMultiSellList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.MultiSellListMsg list);

    /// <summary>Mobius ShopPreviewList (Wear try-on catalog). Called on the simulation thread.</summary>
    void FanoutShopPreviewList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ShopPreviewListMsg list);

    /// <summary>Mobius ShopPreviewInfo (Wear paperdoll overlay). Called on the simulation thread.</summary>
    void FanoutShopPreviewInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ShopPreviewInfoMsg info);

    /// <summary>Mobius Dice broadcast after RollingDice. Called on the simulation thread.</summary>
    void FanoutDice(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.DiceMsg dice);

    /// <summary>Mobius ShowMiniMap from a map item. Called on the simulation thread.</summary>
    void FanoutShowMiniMap(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ShowMiniMapMsg map);

    /// <summary>Mobius ShowCalculator. Called on the simulation thread.</summary>
    void FanoutShowCalculator(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ShowCalculatorMsg calc);

    /// <summary>Mobius ShowXMasSeal. Called on the simulation thread.</summary>
    void FanoutShowXMasSeal(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ShowXMasSealMsg seal);

    /// <summary>Shop window adena/weight/slots snapshot. Called on the simulation thread.</summary>
    void FanoutShopBalance(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ShopBalanceMsg balance);

    void FanoutWarehouseDepositList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.WarehouseDepositListMsg list);

    void FanoutWarehouseWithdrawList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.WarehouseWithdrawListMsg list);

    void FanoutPackageToList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PackageToListMsg list);

    void FanoutPackageSendableList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PackageSendableListMsg list);

    /// <summary>Mobius QuestList journal to the owner. Called on the simulation thread.</summary>
    void FanoutQuestList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.QuestListMsg list);

    void FanoutQuestDirection(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.QuestDirectionNetMsg msg);

    void FanoutShowQuestMark(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.ShowQuestMarkNetMsg msg);

    void FanoutTutorialUi(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.TutorialUiNetMsg msg);
    /// <summary>Full SkillList re-send after a trainer learn (Mobius sends SkillList after RequestAcquireSkill).</summary>
    void FanoutSkillList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.SkillListMsg list);

    /// <summary>Full ShortCutInit re-send (Mobius setActiveClass restores the shortcuts of the new class index).</summary>
    void FanoutShortcutInit(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ShortCutInitMsg init);

    /// <summary>Mobius <c>SendMacroList</c> (one packet per macro, or one empty).</summary>
    void FanoutMacroList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.MacroListMsg list);

    /// <summary>Mobius ChangeWaitType (sit/stand) for <paramref name="objectId"/>. Called on the simulation thread.</summary>
    void FanoutChangeWaitType(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration, int waitType, int x, int y, int z);

    /// <summary>Mobius SocialAction (gesture) for <paramref name="objectId"/>. Called on the simulation thread.</summary>
    void FanoutSocialAction(IReadOnlyList<int> watcherObjectIds, int objectId, uint entityGeneration, Fineage.Protocol.SocialActionId actionId);

    /// <summary>
    /// Mobius <c>MyTargetSelected</c> (selector 0 + colour) or peer <c>TargetSelected</c>
    /// (selector = aiming player + pose). Called on the simulation thread.
    /// </summary>
    void FanoutTargetSelected(
        IReadOnlyList<int> watcherObjectIds,
        int targetObjectId,
        int colorHint,
        int selectorObjectId = 0,
        int x = 0,
        int y = 0,
        int z = 0);

    /// <summary>
    /// Mobius <c>TargetUnselected</c>: the selection was dropped. Self clears
    /// <paramref name="targetObjectId"/>; peers get <paramref name="selectorObjectId"/> of the player who cleared.
    /// Called on the simulation thread.
    /// </summary>
    void FanoutTargetUnselected(IReadOnlyList<int> watcherObjectIds, int targetObjectId, int selectorObjectId = 0);

    /// <summary>Refused <see cref="Fineage.Net.Contract.NetOpcode.AttackRequest"/>; watcher list is the attacker only. Called on the simulation thread.</summary>
    void FanoutAttackRefused(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.AttackRefusedNetMsg refused);

    /// <summary>Mobius <c>ActionFailed</c> (retail 0x25) to unlock the client; does not alter movement or cast state.</summary>
    void FanoutActionFailed(IReadOnlyList<int> watcherObjectIds);

    /// <summary>Mobius <c>AcquireSkillList</c>: the trainer's learnable rows. Called on the simulation thread.</summary>
    void FanoutAcquireSkillList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.AcquireSkillListMsg list);

    /// <summary>Mobius <c>AcquireSkillInfo</c>: the confirmation page for one trainer offer. Called on the simulation thread.</summary>
    void FanoutAcquireSkillInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.AcquireSkillInfoMsg info);

    /// <summary>Mobius <c>ExEnchantSkillList</c>: trainer enchant offers.</summary>
    void FanoutEnchantSkillList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.EnchantSkillListMsg list);

    /// <summary>Mobius <c>ExEnchantSkillInfo</c>: enchant confirmation page for one route.</summary>
    void FanoutEnchantSkillInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.EnchantSkillInfoMsg info);

    /// <summary>Mobius EnchantResult to the enchanter. Called on the simulation thread.</summary>
    void FanoutEnchantResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.EnchantResultMsg result);

    void FanoutAugmentShowMakeWindow(IReadOnlyList<int> watcherObjectIds);
    void FanoutAugmentShowCancelWindow(IReadOnlyList<int> watcherObjectIds);
    void FanoutAugmentPutItemResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.VariationPutItemMsg msg);
    void FanoutAugmentPutRefinerResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.VariationPutRefinerMsg msg);
    void FanoutAugmentPutGemResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.VariationPutGemMsg msg);
    void FanoutAugmentVariationResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.VariationResultMsg msg);
    void FanoutAugmentPutCancelItemResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.VariationCancelItemMsg msg);
    void FanoutAugmentCancelResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.VariationCancelResultMsg msg);

    void FanoutPledgeStatus(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PledgeStatusChangedMsg status);

    void FanoutPledgeMemberList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PledgeMemberListMsg list);

    /// <summary>Mobius PledgeCrest / ExPledgeCrestLarge / AllyCrest reply. Called on the simulation thread.</summary>
    void FanoutCrestData(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.CrestDataNetMsg crest);

    /// <summary>Mobius PledgeReceiveWarList (both tabs). Called on the simulation thread.</summary>
    void FanoutPledgeWarList(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.PledgeWarListNetMsg wars);

    /// <summary>Mobius RelationChanged: per-viewer relation bits for one player. Called on the simulation thread.</summary>
    void FanoutRelationChanged(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.RelationChangedNetMsg relation);

    /// <summary>Mobius PledgeInfo (clan name/crest lookup by id). Called on the simulation thread.</summary>
    void FanoutPledgeInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.PledgeInfoNetMsg info);

    /// <summary>Mobius AllianceInfo. Called on the simulation thread.</summary>
    void FanoutAllyInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.AllyInfoNetMsg info);

    /// <summary>Mobius AskJoinAlly. Called on the simulation thread.</summary>
    void FanoutAllyAskJoin(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.AllyAskJoinNetMsg ask);

    /// <summary>Clan hall auction list (Mobius AuctionManager pages, as data). Called on the simulation thread.</summary>
    void FanoutClanHallList(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.ClanHallListNetMsg halls);

    void FanoutAgitDecoInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.AgitDecoInfoNetMsg deco);

    /// <summary>Mobius <c>ClientSetTime</c> (<see cref="Fineage.Net.Contract.NetOpcode.ClientSetTime"/>).</summary>
    void FanoutClientSetTime(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.ClientSetTimeNetMsg time);

    /// <summary>Castle gate / wall state (<see cref="Fineage.Net.Contract.NetOpcode.DoorStatus"/>).</summary>
    void FanoutDoorStatus(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.DoorStatusNetMsg door);

    /// <summary>Chamberlain castle window (<see cref="Fineage.Net.Contract.NetOpcode.CastleInfo"/>).</summary>
    void FanoutCastleInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.CastleInfoNetMsg castle);

    /// <summary>Manor window (<see cref="Fineage.Net.Contract.NetOpcode.ManorInfo"/>).</summary>
    void FanoutManorInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.ManorInfoNetMsg manor);

    void FanoutFishing(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.FishingEventNetMsg fishing);
    void FanoutSummonInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.SummonInfoNetMsg info);
    void FanoutSummonGone(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.SummonGoneNetMsg gone);

    /// <summary>Pet inventory to its owner (Mobius PetItemList). Called on the simulation thread.</summary>
    void FanoutPetInventory(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.PetInventoryNetMsg inventory);

    void FanoutRide(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.RideNetMsg ride);

    void FanoutPlayerActionState(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.PlayerActionStateNetMsg state);
    /// <summary>Duel ask / ready / start / end (Mobius ExDuelAskStart / ExDuelReady / ExDuelStart / ExDuelEnd).</summary>
    void FanoutDuelEvent(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.DuelEventNetMsg duel);
    /// <summary>An opponent's bars during a duel (Mobius ExDuelUpdateUserInfo).</summary>
    void FanoutDuelUserInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.DuelUserInfoNetMsg info);


    void FanoutClanAskJoin(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ClanAskJoinMsg ask);

    void FanoutClanJoinResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ClanJoinResultMsg result);

    void FanoutPartyAskJoin(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyAskJoinMsg ask);

    void FanoutPartyJoinResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyJoinResultMsg result);

    void FanoutPartyMemberList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMemberListMsg list);

    void FanoutPartyMemberUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMemberUpdateMsg update);

    void FanoutPartySpelled(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.AbnormalStatusUpdateMsg effects);

    void FanoutPartyMemberPosition(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMemberPositionMsg positions);

    void FanoutCommandChannelAskJoin(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.CommandChannelAskJoinMsg ask);

    void FanoutCommandChannelOpen(IReadOnlyList<int> watcherObjectIds);

    void FanoutCommandChannelClose(IReadOnlyList<int> watcherObjectIds);

    void FanoutCommandChannelInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.CommandChannelInfoMsg info);

    void FanoutPartyMatchDetail(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMatchDetailMsg detail);

    void FanoutPartyMatchRoomList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMatchRoomListMsg list);

    void FanoutPartyRoomMemberList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyRoomMemberListMsg list);

    void FanoutPartyRoomMemberUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyRoomMemberUpdateMsg update);

    void FanoutPartyRoomClose(IReadOnlyList<int> watcherObjectIds);

    void FanoutPartyRoomAskJoin(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyRoomAskJoinMsg ask);

    void FanoutPartyMatchWaitingRoom(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PartyMatchWaitingRoomMsg list);

    /// <summary>Mobius <c>ShowBoard</c> (community board HTML chunk).</summary>
    void FanoutShowBoard(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.ShowBoardMsg board);

    /// <summary>Interlude MagicSkillLaunched at hitTime: caster + everyone who sees the caster.</summary>
    void FanoutMagicSkillLaunched(IReadOnlyList<int> watcherObjectIds, int casterObjectId, int skillId, int skillLevel, int[] targetObjectIds,
        SkillHitRow[] hits);

    /// <summary>Interlude MagicSkillCanceled: caster + everyone who sees the caster.</summary>
    void FanoutMagicSkillCanceled(IReadOnlyList<int> watcherObjectIds, int objectId);

    /// <summary>Interlude PlaySound (quest jingles): sent to the listed players only.</summary>
    void FanoutPlaySound(IReadOnlyList<int> watcherObjectIds, int type, string file, int objectId, int x, int y, int z, int delayMs);

    /// <summary>Interlude MonRaceInfo (0xDD) to derby track watchers.</summary>
    void FanoutMonRaceInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.MonRaceInfoNetMsg packet);

    /// <summary>Interlude <c>VehicleInfo</c> (0x59) for a boat actor. Called on the simulation thread.</summary>
    void FanoutVehicleInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.VehicleInfoNetMsg info);

    /// <summary>Interlude <c>VehicleDeparture</c> (0x5A) when a boat leg starts. Called on the simulation thread.</summary>
    void FanoutVehicleDeparture(IReadOnlyList<int> watcherObjectIds, Fineage.Net.Contract.VehicleDepartureNetMsg departure);

    void FanoutTradeAsk(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.TradeAskMsg ask);

    void FanoutTradeRequestResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.TradeRequestResultMsg result);

    void FanoutTradeStart(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.TradeStartMsg start);

    void FanoutTradeOfferUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.TradeOfferUpdateMsg update);

    void FanoutTradeConfirmState(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.TradeConfirmStateMsg state);

    void FanoutTradeFinished(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.TradeFinishedMsg finished);

    /// <summary>Private store type + title for a pawn (self + knownlist).</summary>
    void FanoutPrivateStoreInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PrivateStoreInfoMsg info);

    /// <summary>Sell list window for a buyer who clicked a store pawn.</summary>
    void FanoutPrivateStoreListSell(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PrivateStoreListSellMsg list);

    /// <summary>Buy list window for a visitor who clicked a buy-store pawn.</summary>
    void FanoutPrivateStoreListBuy(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PrivateStoreListBuyMsg list);

    /// <summary>Known recipe ids for one craft book tab.</summary>
    void FanoutRecipeBookList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.RecipeBookListMsg list);

    /// <summary>Self-craft result after RequestRecipeItemMakeSelf.</summary>
    void FanoutRecipeItemMakeInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.RecipeItemMakeInfoMsg info);

    /// <summary>Manufacture recipe list for a visitor who clicked a workshop pawn.</summary>
    void FanoutRecipeShopSellList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.RecipeShopSellListMsg list);

    /// <summary>Manufacturer MP + recipe after make-info / make-item.</summary>
    void FanoutRecipeShopItemInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.RecipeShopItemInfoMsg info);

    void FanoutFriendInviteAsk(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.FriendInviteAskMsg ask);

    void FanoutWeddingEngageAsk(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.WeddingEngageAskMsg ask);

    void FanoutFriendList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.FriendListMsg list);

    void FanoutFriendUpdate(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.FriendUpdateMsg update);

    void FanoutBlockList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.BlockListMsg list);

    /// <summary>Boss schedule rows, the reply to a <c>BossStatusRequest</c>.</summary>
    void FanoutBossStatus(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.BossStatusMsg status);

    /// <summary>One castle's siege state, the reply to a <c>SiegeListRequest</c> and the echo after a change.</summary>
    void FanoutSiegeInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.SiegeInfoMsg info);

    /// <summary>Olympiad period, standing, queue and match slot.</summary>
    void FanoutOlympiadStatus(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.OlympiadStatusMsg status);

    /// <summary>The match both participants were placed in.</summary>
    void FanoutOlympiadMatch(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.OlympiadMatchMsg match);

    /// <summary>One countdown step for both participants.</summary>
    void FanoutOlympiadCountdown(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.OlympiadCountdownMsg countdown);

    /// <summary>The finished match and its reward.</summary>
    void FanoutOlympiadResult(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.OlympiadResultMsg result);

    /// <summary>The Seven Signs record, also the reply to a status request.</summary>
    /// <summary>Seven Signs status record. Called on the simulation thread.</summary>
    void FanoutSevenSignsStatus(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.SevenSignsStatusMsg status);

    /// <summary>The sky tint the record implies, so the client can recolour without polling.</summary>
    void FanoutSevenSignsSky(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.SevenSignsSkyMsg sky);

    /// <summary>The catacomb/necropolis result, also the validation kick.</summary>
    void FanoutDungeonEntered(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.DungeonEnteredMsg entered);

    /// <summary>Mobius <c>ExCursedWeaponList</c>.</summary>
    void FanoutCursedWeaponList(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.CursedWeaponListMsg list);

    /// <summary>Mobius <c>ExCursedWeaponLocation</c>.</summary>
    void FanoutCursedWeaponLocation(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.CursedWeaponLocationMsg location);

    /// <summary>Mobius <c>ExPCCafePointInfo</c>.</summary>
    void FanoutPcCafePointInfo(IReadOnlyList<int> watcherObjectIds, Fineage.Protocol.PcCafePointInfoMsg info);
}

/// <summary>One target row of a damage skill at hitTime (MagicSkillLaunched): damage and Interlude hit flags.</summary>
public readonly record struct SkillHitRow(int TargetObjectId, int Damage, byte Flags);

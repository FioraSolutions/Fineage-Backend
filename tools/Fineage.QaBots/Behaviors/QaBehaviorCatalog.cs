using Fineage.QaBots.Brain;

namespace Fineage.QaBots.Behaviors;

public static class QaBehaviorCatalog
{
    static readonly Dictionary<string, IQaBehavior> Behaviors = new(StringComparer.OrdinalIgnoreCase)
    {
        [new MoveToBehavior().Name] = new MoveToBehavior(),
        [new FightNpcBehavior().Name] = new FightNpcBehavior(),
        [new LootGroundBehavior().Name] = new LootGroundBehavior(),
        [new EquipItemBehavior().Name] = new EquipItemBehavior(),
        [new RestBehavior().Name] = new RestBehavior(),
        [new RelogBehavior().Name] = new RelogBehavior(),
        [new AssertPersistedBehavior().Name] = new AssertPersistedBehavior(),
        [new QuestDialogBehavior().Name] = new QuestDialogBehavior(),
        [new AssertQuestBehavior().Name] = new AssertQuestBehavior(),
        [new GrindLevelBehavior().Name] = new GrindLevelBehavior(),
        [new SkillRotationBehavior().Name] = new SkillRotationBehavior(),
        [new SkillWeaponRefusalBehavior().Name] = new SkillWeaponRefusalBehavior(),
        [new AssertAcisSkillsBehavior().Name] = new AssertAcisSkillsBehavior(),
        [new AssertAcisKillRewardBehavior().Name] = new AssertAcisKillRewardBehavior(),
        [new GrindHuntingGroundBehavior().Name] = new GrindHuntingGroundBehavior(),
        [new BuyMerchantSupplyBehavior().Name] = new BuyMerchantSupplyBehavior(),
        [new QaLoadtestRelocateBehavior().Name] = new QaLoadtestRelocateBehavior(),
        [new VerifySoulshotBehavior().Name] = new VerifySoulshotBehavior(),
        [new AutonomousProgressionBehavior().Name] = new AutonomousProgressionBehavior(),
        [new GatekeeperTravelBehavior().Name] = new GatekeeperTravelBehavior(),
        [new PartyInviteBehavior().Name] = new PartyInviteBehavior(),
        [new PartyAnswerBehavior().Name] = new PartyAnswerBehavior(),
        [new PartySharedKillBehavior().Name] = new PartySharedKillBehavior(),
        [new PartyMoveFarBehavior().Name] = new PartyMoveFarBehavior(),
        [new PartySoloKillNoShareBehavior().Name] = new PartySoloKillNoShareBehavior(),
        [new PartyLeaveBehavior().Name] = new PartyLeaveBehavior(),
        [new ClanCreateExpectBehavior().Name] = new ClanCreateExpectBehavior(),
        [new ClanInviteBehavior().Name] = new ClanInviteBehavior(),
        [new ClanAnswerBehavior().Name] = new ClanAnswerBehavior(),
        [new ClanLeaderLeaveRefusedBehavior().Name] = new ClanLeaderLeaveRefusedBehavior(),
        [new ClanMemberLeaveBehavior().Name] = new ClanMemberLeaveBehavior(),
        [new ClanInviteExpectJoinPenaltyBehavior().Name] = new ClanInviteExpectJoinPenaltyBehavior(),
        [new ClanAssertMemberBehavior().Name] = new ClanAssertMemberBehavior(),
        [new ClanDissolveBehavior().Name] = new ClanDissolveBehavior(),
        [new ClanAssertNoClanBehavior().Name] = new ClanAssertNoClanBehavior(),
    };

    public static IQaBehavior Resolve(string name) =>
        Behaviors.TryGetValue(name, out var behavior)
            ? behavior
            : throw new InvalidOperationException($"unknown QA behavior '{name}'");
}
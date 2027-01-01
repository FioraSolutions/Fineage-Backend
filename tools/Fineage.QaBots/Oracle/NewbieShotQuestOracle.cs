using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Oracle;

/// <summary>
/// Mobius CT0 Interlude newbie shot gifts (Q255 / Q999 / Newbie Helper 256) keyed by race and mystic flag.
/// Source: <c>scripts/gen_t0_tutorial.py</c>, <c>tests/Fineage.Game.Tests/NewbieTutorialChainTests</c>.
/// </summary>
public static class NewbieShotQuestOracle
{
    public const int TutorialQuestId = 255;
    public const int T0QuestId = 999;
    public const int NewbieGuideQuestId = 256;

    public const int BlueGemItemId = 6353;
    public const int NoviceSoulshotItemId = 5789;
    public const int NoviceSpiritshotItemId = 5790;
    public const int GradeSoulshotItemId = 1835;
    public const int GradeSpiritshotItemId = 2509;
    public const int NewbieTravelTokenItemId = 8542;

    public static readonly int[] RecommendationItemIds = [1067, 1068, 1069, 1070, 1498, 1496];

    static readonly (int GrandMasterNpcId, string GrandMasterEventSuffix, int NewbieHelperNpcId, int RecommendationItemId, int GuideNpcId)[] ByRace =
    [
        (30008, "30008_02", 30009, 1067, 30598),
        (30370, "30370_02", 30400, 1069, 30599),
        (30129, "30129_02", 30131, 1070, 30600),
        (30573, "30573_02", 30575, 1496, 30601),
        (30528, "30528_02", 30530, 1498, 30602),
    ];

    static readonly (int GrandMasterNpcId, string GrandMasterEventSuffix, int NewbieHelperNpcId, int RecommendationItemId)[] HumanMystic =
    [
        (30017, "30017_02", 30019, 1068),
    ];

    public static bool TryResolveRace(int classId, out int race)
    {
        foreach (var (id, r, _) in AcisClassSkillOracle.StarterClasses)
        {
            if (id == classId)
            {
                race = r;
                return true;
            }
        }

        race = 0;
        foreach (var (id, r, _) in AcisClassSkillOracle.StarterClasses)
        {
            if (RootClass(classId) == RootClass(id))
            {
                race = r;
                return true;
            }
        }

        return false;
    }

    static int RootClass(int classId) =>
        classId switch
        {
            >= 0 and <= 9 => 0,
            >= 10 and <= 17 => 10,
            >= 18 and <= 24 => 18,
            >= 25 and <= 30 => 25,
            >= 31 and <= 37 => 31,
            >= 38 and <= 43 => 38,
            >= 44 and <= 52 => 44,
            53 => 53,
            _ => classId,
        };

    public static bool IsMageBaseClass(int classId) =>
        classId is 10 or 25 or 38 or 49;

    public static int PrimaryShotItemId(int classId, int configuredDefaultShotItemId) =>
        IsMageBaseClass(classId)
            ? NoviceSpiritshotItemId
            : NoviceSoulshotItemId;

    public static int GradeShotItemId(int classId) =>
        IsMageBaseClass(classId) ? GradeSpiritshotItemId : GradeSoulshotItemId;

    public static int CountShots(QaWorldSnapshot snapshot, int classId)
    {
        int novice = IsMageBaseClass(classId) ? NoviceSpiritshotItemId : NoviceSoulshotItemId;
        int grade = GradeShotItemId(classId);
        return QaShotInventory.CountItem(snapshot, novice) + QaShotInventory.CountItem(snapshot, grade);
    }

    public static bool HasGrandMasterRecommendation(QaWorldSnapshot snapshot, int classId)
    {
        if (!TryResolveRace(classId, out int race))
            return false;
        if (race == 0 && IsMageBaseClass(classId))
            return QaShotInventory.CountItem(snapshot, HumanMystic[0].RecommendationItemId) > 0;
        if (race < 0 || race >= ByRace.Length)
            return false;
        return QaShotInventory.CountItem(snapshot, ByRace[race].RecommendationItemId) > 0;
    }

    public static bool IsNewbieGuideGiftComplete(QaWorldSnapshot snapshot) =>
        QaShotInventory.CountItem(snapshot, NewbieTravelTokenItemId) >= 12;

    public static bool ShouldPursueNewbieShotQuest(QaWorldSnapshot snapshot, int minShotStack)
    {
        if (snapshot.Level > 5)
            return false;
        if (CountShots(snapshot, snapshot.ClassId) >= minShotStack)
            return false;
        if (IsNewbieGuideGiftComplete(snapshot))
            return false;
        return TryResolveRace(snapshot.ClassId, out _);
    }

    public static NewbieShotQuestStep NextStep(QaWorldSnapshot snapshot)
    {
        int classId = snapshot.ClassId;
        if (snapshot.Level > 5)
            return NewbieShotQuestStep.None;
        if (!TryResolveRace(classId, out int race))
            return NewbieShotQuestStep.None;

        if (IsNewbieGuideGiftComplete(snapshot))
            return NewbieShotQuestStep.None;

        if (HasGrandMasterRecommendation(snapshot, classId))
        {
            int gm = GrandMasterNpcId(classId, race);
            return new NewbieShotQuestStep(
                NewbieShotQuestAction.TalkGrandMaster,
                $"has_rec npc={gm}",
                gm,
                GrandMasterBypass(classId, race));
        }

        if (QaShotInventory.CountItem(snapshot, BlueGemItemId) > 0)
        {
            int helper = NewbieHelperNpcId(classId, race);
            return new NewbieShotQuestStep(NewbieShotQuestAction.TalkNewbieHelper, "has_gem", helper);
        }

        if (CountShots(snapshot, classId) >= 50)
        {
            int guide = GuideNpcId(race);
            return new NewbieShotQuestStep(NewbieShotQuestAction.TalkNewbieGuide, "shots_before_guide", guide);
        }

        if (QaShotInventory.CountItem(snapshot, BlueGemItemId) == 0 && CountShots(snapshot, classId) < 10)
        {
            return new NewbieShotQuestStep(
                NewbieShotQuestAction.HuntGremlin,
                "tutorial_gem_hunt",
                FightNpcTemplateId: 18342);
        }

        int helperNpc = NewbieHelperNpcId(classId, race);
        return new NewbieShotQuestStep(NewbieShotQuestAction.TalkNewbieHelper, "helper_bootstrap", helperNpc);
    }

    public static int NewbieHelperNpcId(int classId, int race)
    {
        if (race == 0 && IsMageBaseClass(classId))
            return HumanMystic[0].NewbieHelperNpcId;
        return ByRace[race].NewbieHelperNpcId;
    }

    public static int GrandMasterNpcId(int classId, int race)
    {
        if (race == 0 && IsMageBaseClass(classId))
            return HumanMystic[0].GrandMasterNpcId;
        return ByRace[race].GrandMasterNpcId;
    }

    public static string GrandMasterBypass(int classId, int race)
    {
        if (race == 0 && IsMageBaseClass(classId))
            return $"quest_event:{T0QuestId}:{HumanMystic[0].GrandMasterEventSuffix}";
        return $"quest_event:{T0QuestId}:{ByRace[race].GrandMasterEventSuffix}";
    }

    public static int GuideNpcId(int race) => ByRace[race].GuideNpcId;
}

public enum NewbieShotQuestAction
{
    TalkNewbieHelper,
    TalkGrandMaster,
    TalkNewbieGuide,
    HuntGremlin,
}

public readonly record struct NewbieShotQuestStep(
    NewbieShotQuestAction Action,
    string Reason,
    int NpcTemplateId = 0,
    string? BypassCommand = null,
    int FightNpcTemplateId = 0)
{
    public static NewbieShotQuestStep None =>
        new(NewbieShotQuestAction.TalkNewbieHelper, "none");
}
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Brain;

public static class QaShotSupply
{
    public static int CountShotStack(QaWorldSnapshot snapshot, QaAutonomousBrainConfig config) =>
        NewbieShotQuestOracle.CountShots(snapshot, snapshot.ClassId);

    public static int ResolveAutoShotItemId(QaWorldSnapshot snapshot, QaAutonomousBrainConfig config)
    {
        int classId = snapshot.ClassId;
        int novice = NewbieShotQuestOracle.IsMageBaseClass(classId)
            ? NewbieShotQuestOracle.NoviceSpiritshotItemId
            : NewbieShotQuestOracle.NoviceSoulshotItemId;
        if (QaShotInventory.CountItem(snapshot, novice) > 0)
            return novice;
        int grade = NewbieShotQuestOracle.GradeShotItemId(classId);
        if (QaShotInventory.CountItem(snapshot, grade) > 0)
            return grade;
        return config.ShotItemId;
    }
}
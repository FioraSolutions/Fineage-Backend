using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Motors;

public enum QaMageSchoolExitPhase
{
    NotApplicable = 0,
    HeadingToDoor,
    DoorCleared,
}

public enum QaElvenVillageExitPhase
{
    NotApplicable = 0,
    FollowingExitPolyline,
    Cleared,
}

/// <summary>Persistent exit state so peace-zone navigation does not flip legs when Y or distance thresholds change mid-walk.</summary>
public sealed class QaPeaceZoneExitProgress
{
    public QaMageSchoolExitPhase MageSchool { get; set; } = QaMageSchoolExitPhase.NotApplicable;
    public QaElvenVillageExitPhase ElvenVillage { get; set; } = QaElvenVillageExitPhase.NotApplicable;

    public static QaPeaceZoneExitProgress? FromAutonomousState(Brain.QaAutonomousBrainPolicyState? state) =>
        state is null ? null : state.PeaceZoneExit;

    public void SyncFromPosition(int x, int y, int z)
    {
        if (StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z)
            || QaTiMageStarterPeace.Contains(x, y, z))
        {
            if (MageSchool == QaMageSchoolExitPhase.NotApplicable
                || MageSchool == QaMageSchoolExitPhase.DoorCleared && StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z))
            {
                if (StarterTempleExits.IsNearTalkingIslandMageSchoolExit(x, y, z))
                    MageSchool = QaMageSchoolExitPhase.DoorCleared;
                else
                    MageSchool = QaMageSchoolExitPhase.HeadingToDoor;
            }
        }
        else
        {
            MageSchool = QaMageSchoolExitPhase.NotApplicable;
        }

        if (ElvenVillageExits.IsInsideElvenVillagePeace(x, y, z))
        {
            if (ElvenVillage == QaElvenVillageExitPhase.NotApplicable
                || ElvenVillage == QaElvenVillageExitPhase.Cleared)
                ElvenVillage = QaElvenVillageExitPhase.FollowingExitPolyline;
        }
        else if (ElvenVillage != QaElvenVillageExitPhase.NotApplicable)
        {
            ElvenVillage = QaElvenVillageExitPhase.Cleared;
        }
    }

    public bool RequiresMageDoorFirst(int x, int y, int z)
    {
        SyncFromPosition(x, y, z);
        return MageSchool == QaMageSchoolExitPhase.HeadingToDoor
            || (StarterTempleExits.IsInsideTalkingIslandMageStarter(x, y, z)
                && MageSchool != QaMageSchoolExitPhase.DoorCleared);
    }

    public bool RequiresElvenPolylineFirst(int x, int y, int z)
    {
        SyncFromPosition(x, y, z);
        return ElvenVillage == QaElvenVillageExitPhase.FollowingExitPolyline
            && ElvenVillageExits.IsInsideElvenVillagePeace(x, y, z);
    }
}
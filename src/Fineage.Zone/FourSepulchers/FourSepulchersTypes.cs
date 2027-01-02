namespace Fineage.Zone.FourSepulchers;

public enum FourSepulchersEntryFailure
{
    None,
    WrongNpc,
    HallFull,
    NotEntryPhase,
    NotInParty,
    PartyTooSmall,
    NotPartyLeader,
    MemberMissingPass,
    MemberMissingChapelKey,
    MemberOutOfRange
}

public enum FourSepulchersEffectKind
{
    CloseAllDoors,
    OpenDoor,
    ScheduleDoorClose,
    TeleportMember,
    ConsumePass,
    RemoveChapelKeys,
    SpawnKeyBox,
    DespawnNpc,
    GiveChapelKey,
    SpawnHalisha,
    SpawnWigoth,
    ResetHall
}

public readonly record struct FourSepulchersTeleport(int ObjectId, int X, int Y, int Z);

public readonly record struct FourSepulchersEffect(
    FourSepulchersEffectKind Kind,
    int Int0 = 0,
    int Int1 = 0,
    int Int2 = 0,
    int Int3 = 0,
    FourSepulchersTeleport Teleport = default);

public readonly record struct FourSepulchersPartyMemberSnapshot(
    int ObjectId,
    bool Dead,
    bool InRange,
    int EntrancePassCount,
    int ChapelKeyCount);

public sealed class FourSepulchersHallState
{
    public bool Occupied;
    public bool Cleared;
    public int CurrentRoom;
    public bool KeyBoxActive;
    public int KeyBoxObjectId;
    public int ShadowLayoutIndex = -1;
    public bool HalishaSpawned;
    public int HalishaObjectId;
    public bool WigothSpawned;
    public int WigothObjectId;
    public readonly HashSet<int> MemberObjectIds = [];
    public readonly HashSet<int> WaveMobObjectIds = [];
}
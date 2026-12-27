namespace Fineage.Protocol;

/// <summary>Mobius CT0 Interlude <c>RequestActionUse</c> pet / servitor orders (#1473).</summary>
public enum SummonActionOwner
{
    PetOrServitor,
    PetOnly,
    ServitorOnly,
}

public enum SummonActionKind
{
    ToggleFollow,
    Attack,
    Stop,
    PickUp,
    UnsummonPet,
    UnsummonServitor,
    MoveTo,
    SinEaterChat,
    SpecialSkill,
}

/// <summary>How a special action picks its skill target (Mobius <c>RequestActionUse.useSkill</c>).</summary>
public enum SummonSkillTarget
{
    None,
    Current,
    Owner,
    DoorOrFlag,
}

public readonly record struct SummonActionEntry(
    SummonActionOwner Owner,
    SummonActionKind Kind,
    string? SkillName = null,
    int SkillId = 0,
    SummonSkillTarget Target = SummonSkillTarget.None);

/// <summary>Pure routing table for summon <c>RequestActionUse</c> ids.</summary>
public static class SummonActionTable
{
    static readonly Dictionary<int, SummonActionEntry> Map = new()
    {
        [15] = new(SummonActionOwner.PetOrServitor, SummonActionKind.ToggleFollow),
        [16] = new(SummonActionOwner.PetOrServitor, SummonActionKind.Attack),
        [17] = new(SummonActionOwner.PetOrServitor, SummonActionKind.Stop),
        [18] = new(SummonActionOwner.PetOrServitor, SummonActionKind.PickUp),
        [19] = new(SummonActionOwner.PetOrServitor, SummonActionKind.UnsummonPet),
        [21] = new(SummonActionOwner.ServitorOnly, SummonActionKind.ToggleFollow),
        [22] = new(SummonActionOwner.ServitorOnly, SummonActionKind.Attack),
        [23] = new(SummonActionOwner.ServitorOnly, SummonActionKind.Stop),
        [32] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [36] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "RangeDebuff", 0, SummonSkillTarget.Current),
        [39] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "RangeDD", 0, SummonSkillTarget.Current),
        [41] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, null, 4230, SummonSkillTarget.DoorOrFlag),
        [42] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "HealMagic", 0, SummonSkillTarget.Current),
        [43] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [44] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [45] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "HealMagic", 0, SummonSkillTarget.Owner),
        [46] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [47] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [48] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [52] = new(SummonActionOwner.ServitorOnly, SummonActionKind.UnsummonServitor),
        [53] = new(SummonActionOwner.ServitorOnly, SummonActionKind.MoveTo),
        [54] = new(SummonActionOwner.PetOrServitor, SummonActionKind.MoveTo),
        [1000] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, null, 4079, SummonSkillTarget.DoorOrFlag),
        [1001] = new(SummonActionOwner.PetOrServitor, SummonActionKind.SinEaterChat),
        [1003] = new(SummonActionOwner.PetOrServitor, SummonActionKind.SpecialSkill, "PhysicalSpecial", 0, SummonSkillTarget.Current),
        [1004] = new(SummonActionOwner.PetOrServitor, SummonActionKind.SpecialSkill, "Buff", 0, SummonSkillTarget.Owner),
        [1005] = new(SummonActionOwner.PetOrServitor, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [1006] = new(SummonActionOwner.PetOrServitor, SummonActionKind.SpecialSkill, "Heal", 0, SummonSkillTarget.Owner),
        [1007] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Buff1", 0, SummonSkillTarget.Owner),
        [1008] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Buff2", 0, SummonSkillTarget.Owner),
        [1009] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [1010] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Buff1", 0, SummonSkillTarget.Owner),
        [1011] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Buff2", 0, SummonSkillTarget.Owner),
        [1012] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DDMagic", 0, SummonSkillTarget.Current),
        [1013] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DeBuff1", 0, SummonSkillTarget.Current),
        [1014] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "DeBuff2", 0, SummonSkillTarget.Current),
        [1015] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "Heal", 0, SummonSkillTarget.Current),
        [1016] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial1", 0, SummonSkillTarget.Current),
        [1017] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial2", 0, SummonSkillTarget.Current),
        [1031] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial1", 0, SummonSkillTarget.Current),
        [1032] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial2", 0, SummonSkillTarget.Current),
        [1033] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial3", 0, SummonSkillTarget.Current),
        [1034] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial1", 0, SummonSkillTarget.Current),
        [1035] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial2", 0, SummonSkillTarget.Current),
        [1036] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial1", 0, SummonSkillTarget.Current),
        [1037] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial2", 0, SummonSkillTarget.Current),
        [1038] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, "PhysicalSpecial3", 0, SummonSkillTarget.Current),
        [1039] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, null, 5110, SummonSkillTarget.Current),
        [1040] = new(SummonActionOwner.ServitorOnly, SummonActionKind.SpecialSkill, null, 5111, SummonSkillTarget.Current),
    };

    /// <summary>Action ids Mobius binds without an NPC <c>skill name=</c> parameter.</summary>
    public static readonly int[] NoNpcParameterActionIds = [41, 1000, 1039, 1040];

    public static bool TryGet(int actionId, out SummonActionEntry entry) => Map.TryGetValue(actionId, out entry);

    /// <summary>Mobius passive summons cannot receive an attack order.</summary>
    public static bool IsPassiveSummonNpc(int npcId) =>
        npcId is 12564 or 12621 or (>= 14702 and <= 14736);

    public static IEnumerable<int> AllIds => Map.Keys;
}

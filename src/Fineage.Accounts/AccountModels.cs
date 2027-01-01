using Fineage.Game.Quests;

namespace Fineage.Accounts;

public enum CreateCharacterStatus
{
    Ok,
    AccountMissing,
    NameTaken,
    TooMany,
    InvalidName
}

public enum AddAccountStatus
{
    Created,
    NameTaken,
    EmailTaken
}

public sealed record AccountCredential(string AccountName, string PasswordHash, string PasswordSalt, int Iterations);

/// <summary>
/// One saved stack. <see cref="EquippedSlot"/> is a paperdoll index, or -1 in the bag.
/// <see cref="EnchantLevel"/> is 0 for a stack and for an unenchanted piece. Older saves omit it and load as 0.
/// <see cref="ObjectId"/> is the durable Mobius-style instance id; 0 means allocate on next persist/load.
/// Null <c>Items</c> on a character means the kit was never granted.
/// </summary>
public sealed record StoredItem(
    int ItemId,
    int Count,
    int EquippedSlot,
    int EnchantLevel = 0,
    int ObjectId = 0,
    int CustomType1 = 0,
    int CustomType2 = 0,
    int Option1 = 0,
    int Option2 = 0);

/// <summary>One Mobius <c>character_macroses</c> row (id, icon, name, descr, acronym, commands).</summary>
public sealed record StoredMacro(
    int Id,
    int Icon,
    string Name,
    string Descr,
    string Acronym,
    IReadOnlyList<StoredMacroCmd> Commands)
{
    public const int MaxMacros = 48;
    public const int MaxCommands = 12;
    public const int MaxCommandsLength = 255;
    public const int MaxDescrLength = 32;
    public const int FirstId = 1000;
}

/// <summary>One command inside a <see cref="StoredMacro"/> (Mobius <c>MacroCmd</c>).</summary>
public sealed record StoredMacroCmd(int Entry, int Type, int D1, int D2, string Cmd);

/// <summary>
/// One Mobius <c>character_shortcuts</c> row. <see cref="Slot"/> is 0..11 on <see cref="Page"/> 0..9.
/// <see cref="Type"/> is 1 item (id = item object id), 2 skill (id = skill id, level = skill level),
/// 3 action, 4 macro, 5 recipe. Null <c>Shortcuts</c> on a character means none were ever saved.
/// </summary>
public sealed record StoredShortcut(int Slot, int Page, int Type, int Id, int Level)
{
    public const int SlotsPerPage = 12;
    public const int MaxPages = 10;
    public const int TypeItem = 1;
    public const int TypeSkill = 2;
    public const int TypeAction = 3;
    public const int TypeMacro = 4;
    public const int TypeRecipe = 5;

    /// <summary>Client world slot (slot + page * 12).</summary>
    public int WorldSlot => Slot + Page * SlotsPerPage;

    public bool IsValid =>
        Slot >= 0 && Slot < SlotsPerPage &&
        Page >= 0 && Page < MaxPages &&
        Type >= TypeItem && Type <= TypeRecipe &&
        IdValidForType && Level >= 0;

    /// <summary>Mobius sit/stand is action id 0; item and skill ids must stay positive.</summary>
    bool IdValidForType => Type switch
    {
        TypeAction => Id >= 0,
        TypeItem or TypeSkill => Id > 0,
        _ => Id > 0
    };
}

/// <summary>
/// One Mobius <c>character_skills</c> row: a skill learned from a trainer (or quest). Auto-granted skills
/// are not stored; they are re-derived from the class tree at enter. Null <c>LearnedSkills</c> = none saved.
/// <para>
/// Interlude skill enchant (<c>RequestExEnchantSkill</c>) does <b>not</b> use a separate column: Mobius writes the
/// enchanted skill level into the same <c>skill_level</c> field (enchanted ranks are extra levels on the skill
/// definition). When Fineage wires EnchantSkill, bump <see cref="Level"/> here and rebuild KnownSkills — the
/// passive fold already reads that level for <c>ValueAt</c>.
/// </para>
/// </summary>
public sealed record StoredSkill(int SkillId, int Level)
{
    public bool IsValid => SkillId > 0 && Level > 0 && Level < 1000;
}

/// <summary>
/// Mobius <c>character_skills_save</c> row: active abnormal remaining time across logout.
/// </summary>
public sealed record StoredEffect(
    int SkillId,
    int Level,
    int RemainingSeconds,
    long ReuseDelayMs = 0,
    long SystimeMs = 0,
    int RestoreType = 0,
    int MdotTicksRemaining = 0,
    long MdotNextTickAtUnixMs = 0)
{
    /// <summary>Mobius restore_type 0: an abnormal still running at logout (remaining_time &gt; 0).</summary>
    public bool IsEffect => RestoreType == 0 && SkillId > 0 && Level > 0 && RemainingSeconds > 0;

    /// <summary>A reuse timestamp that has not yet expired (Mobius systime / reuse_delay).</summary>
    public bool IsReuse => SkillId > 0 && SystimeMs > 0 && ReuseDelayMs > 0;

    public bool IsValid => IsEffect || IsReuse;
}

public sealed record CharacterRecord(
    int Id,
    string Name,
    string Account,
    int ClassId,
    int Race,
    int Sex,
    int Level,
    IReadOnlyList<StoredItem>? Items = null,
    int HairStyle = 0,
    int HairColor = 0,
    int Face = 0,
    bool HasPosition = false,
    int X = 0,
    int Y = 0,
    int Z = 0,
    DateTimeOffset CreatedAt = default,
    DateTimeOffset LastAccess = default,
    DateTimeOffset? DeleteAt = null,
    int MaxHp = 0,
    int Hp = 0,
    int MaxMp = 0,
    int Mp = 0,
    int Sp = 0,
    long Adena = 0,
    string Title = "",
    int ClanId = 0,
    long ClanJoinExpiryUnixMs = 0,
    long ClanCreateExpiryUnixMs = 0,
    long Exp = 0,
    IReadOnlyList<QuestSaveRow>? Quests = null,
    IReadOnlyList<StoredItem>? Warehouse = null,
    IReadOnlyList<StoredItem>? Freight = null,
    bool Newbie = true,
    /// <summary>aCis <c>Player.getNewbie()</c> one-time reward bits (MissQueen 16/32, etc.).</summary>
    int NewbieRewardMask = 0,
    IReadOnlyList<StoredShortcut>? Shortcuts = null,
    /// <summary>Mobius auto soul/spirit shot item ids (RequestAutoSoulShot). Null = never saved.</summary>
    IReadOnlyList<int>? AutoShotItemIds = null,
    /// <summary>Mobius <c>character_macroses</c>. Null = never saved.</summary>
    IReadOnlyList<StoredMacro>? Macros = null,
    IReadOnlyList<StoredSkill>? LearnedSkills = null,
    int DeathPenaltyLevel = 0,
    int Karma = 0,
    int PkKills = 0,
    int PvpKills = 0,
    IReadOnlyList<int>? KnownRecipes = null,
    IReadOnlyList<StoredSocial>? Friends = null,
    IReadOnlyList<StoredSocial>? Blocked = null,
    bool BlockAll = false,
    int HennaDye1 = 0,
    int HennaDye2 = 0,
    int HennaDye3 = 0,
    IReadOnlyList<StoredEffect>? Effects = null,
    CharacterClassState? ClassState = null,
    int MaxCp = 0,
    int Cp = 0,
    /// <summary>
    /// Whether <see cref="BlockAll"/> carries a real saved value. <c>characters.block_all</c> is nullable because a
    /// database that never stored the flag must not overwrite one that did with a default <c>false</c> (#1224).
    /// </summary>
    bool BlockAllKnown = false)
{
    /// <summary>Mobius <c>getBaseClass</c>: the class the character was created into (falls back to the active class).</summary>
    public int BaseClassId => ClassState is { BaseClassId: > 0 } s ? s.BaseClassId : ClassId;

    public bool Noble => ClassState?.Noble ?? false;

    /// <summary>Remaining whole seconds until hard delete. Zero when the character is not pending.</summary>
    public int DeleteSecondsLeft(DateTimeOffset now)
    {
        if (DeleteAt is not { } at)
            return 0;
        long remainingMs = at.ToUnixTimeMilliseconds() - now.ToUnixTimeMilliseconds();
        if (remainingMs <= 0)
            return 0;
        return (int)(remainingMs / 1000);
    }

    public bool IsPendingDelete => DeleteAt != null;
}

/// <summary>
/// A character delete recorded in the outbox <c>character_deleted</c> (#1181). The delete writes it in its own
/// transaction; the zone is the only ledger writer and posts the closing move for <see cref="CharacterId"/>, then marks
/// the event handled in the transaction that wrote that move.
/// </summary>
public sealed record CharacterDeletedEvent(long EventId, int CharacterId);

/// <summary>One friend or block-list entry (Mobius character_friends row with a name snapshot).</summary>
public sealed record StoredSocial(int ObjectId, string Name);

/// <summary>One persisted clan member. <see cref="CharacterId"/> is the zone object id.</summary>
public sealed record ClanMemberRecord(
    int CharacterId,
    string Account,
    string Name,
    int ClassId,
    int Level,
    int PledgeType);

/// <summary>
/// Persisted clan. Crest id stays 0 until crests exist. Times are unix milliseconds; 0 means none.
/// <see cref="CastleId"/> is Mobius <c>clan_data.hasCastle</c>. 0 means the clan owns no castle.
/// </summary>
public sealed record ClanRecord(
    int Id,
    string Name,
    int Level,
    int LeaderId,
    int CrestId,
    long DissolvingExpiryUnixMs,
    long CharPenaltyExpiryUnixMs,
    IReadOnlyList<ClanMemberRecord> Members,
    int CastleId = 0,
    /// <summary>Mobius <c>clan_skills</c> book (id → level). Applied to online members via ZoneEntity.ClanSkills.</summary>
    IReadOnlyDictionary<int, int>? Skills = null,
    /// <summary>Reputation, sub-units, privileges, wars, ally, member grades, warehouse (see <see cref="ClanDetails"/>).</summary>
    ClanDetails? Details = null);

/// <summary>
/// Persisted castle row. Owner 0 is an NPC castle. Tax is a percent. Times are unix milliseconds.
/// <see cref="Treasury"/> is Mobius <c>castle.treasury</c>; <see cref="DoorUpgrades"/> is <c>castle_doorupgrade</c>
/// (door id → HP ratio 2 / 3 / 5).
/// </summary>
/// <summary>One persisted mercenary post (<c>castle_siege_guards.isHired = 1</c>).</summary>
public sealed record HiredSiegeGuardSave(int ItemId, int NpcId, int X, int Y, int Z, int Heading, int GroundObjectId = 0);

public sealed record CastleSave(
    int Id,
    int OwnerClanId,
    int TaxPercent,
    long SiegeUnixMs,
    bool RegistrationClosed,
    bool ScheduleAccepted,
    bool InProgress,
    long EndsUnixMs,
    long Treasury = 0,
    IReadOnlyDictionary<int, int>? DoorUpgrades = null,
    IReadOnlyList<HiredSiegeGuardSave>? HiredGuards = null);

/// <summary>
/// One <c>castle_manor_production</c> row (Mobius <c>SeedProduction</c>): seeds a castle sells this period or the next.
/// </summary>
public sealed record ManorProductionSave(int CastleId, int SeedId, long Amount, long StartAmount, long Price, bool NextPeriod);

/// <summary>
/// One <c>castle_manor_procure</c> row (Mobius <c>CropProcure</c>): crops a castle buys; reward type 1 / 2 picks the reward item.
/// </summary>
public sealed record ManorProcureSave(int CastleId, int CropId, long Amount, long StartAmount, long Price, int RewardType, bool NextPeriod);

/// <summary>
/// One pet (Mobius <c>pets</c> row, keyed by the control item's object id): who last owned it, its npc, name, level,
/// exp, HP / MP, meal meter and the pet inventory. Survives logout, trade of the collar and server restarts.
/// </summary>
public sealed record StoredPet(
    int ControlObjectId,
    int OwnerCharacterId,
    int NpcId,
    string Name,
    int Level,
    long Exp,
    int CurHp,
    int CurMp,
    int Fed,
    IReadOnlyList<StoredItem> Items);

/// <summary>One <c>siege_clans</c> row. Owner clans are not stored; side is attacker, defender, or pending.</summary>
public sealed record SiegeClanSave(int CastleId, int ClanId, int Side);

/// <summary>Character clan id and penalty expiries written with a clan mutation.</summary>
public readonly record struct CharacterClanState(
    string Account,
    int CharacterId,
    int ClanId,
    long JoinExpiryUnixMs,
    long CreateExpiryUnixMs);

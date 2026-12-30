using System.Text.RegularExpressions;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Protocol;

namespace Fineage.Accounts;

/// <summary>
/// Shared character-select lobby logic for Login and Zone post-restart sessions.
/// </summary>
public sealed class CharacterLobbyService
{
    /// <summary>Item ids reserved per created character; the largest Interlude starter kit is far below this.</summary>
    public const int StarterKitIdBlock = 64;

    readonly IAccountStore _store;
    readonly IHandoffStore _handoff;
    readonly GameData _game;
    readonly TimeProvider _time;
    readonly int _deleteAfterDays;
    readonly CharacterCreateOptions _create;
    readonly Action<string> _warn;
    readonly ClassCatalog _classes;
    readonly IReadOnlySet<int> _allowedClasses;
    readonly IReadOnlySet<int> _allowedRaces;
    readonly EconomyLedger? _ledger;
    readonly LedgerTxSequence? _ledgerIds;

    public CharacterLobbyService(
        IAccountStore store,
        IHandoffStore handoff,
        TimeProvider time,
        CharacterCreateOptions? create = null,
        int? deleteAfterDays = null,
        GameData? game = null,
        Action<string>? warn = null,
        EconomyLedger? ledger = null,
        LedgerTxSequence? ledgerIds = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _handoff = handoff ?? throw new ArgumentNullException(nameof(handoff));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _game = game ?? GameData.LoadDefault();
        _deleteAfterDays = deleteAfterDays ?? CharacterRules.DefaultDeleteAfterDays;
        if (_deleteAfterDays < 0)
            throw new ArgumentOutOfRangeException(nameof(deleteAfterDays));
        _create = create ?? CharacterCreateOptions.Default;
        _warn = warn ?? (message => Console.WriteLine("[LOBBY] warning: " + message));
        _classes = _game.Classes ?? throw new InvalidOperationException("Class templates were not loaded.");
        _allowedClasses = _create.AllowedClasses ?? _classes.BaseClassIdSet;
        _allowedRaces = _create.AllowedRaces ?? _classes.BaseRaceSet;
        if (ledger != null ^ ledgerIds != null)
            throw new ArgumentException("Lobby ledger requires both EconomyLedger and LedgerTxSequence.");
        _ledger = ledger;
        _ledgerIds = ledgerIds;
        _classes.EnsureCreatable(_allowedClasses);
        foreach (int race in _allowedRaces)
        {
            if (!_classes.BaseRaceSet.Contains(race))
                throw new InvalidDataException($"Race {race} is not a creatable race.");
        }

        EnsurePlaytestTemplates();
    }

    public IReadOnlySet<int> CreatableClassIds => _allowedClasses;

    public LobbyResult<CharacterRecord> CreateHuman(
        string account,
        string name,
        int classId,
        int race = 0,
        int sex = 0,
        int hairStyle = 0,
        int hairColor = 0,
        int face = 0)
    {
        if (!_store.AccountExists(account))
            return LobbyResult<CharacterRecord>.Fail("auth_required", "Login required.");
        if (!_create.CreateAllowed)
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.CreateNotAllowed, "Character creation is turned off.");

        if (ClassifyName(name) is { } nameCode)
            return LobbyResult<CharacterRecord>.Fail(nameCode, NameMessage(nameCode));
        if (sex is not (HumanClasses.SexMale or HumanClasses.SexFemale))
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.SexNotSupported, "Sex must be male or female.");
        if (!AppearanceOk(sex, hairStyle, hairColor, face))
        {
            _warn($"create appearance rejected account={account} sex={sex} hairStyle={hairStyle} hairColor={hairColor} face={face}");
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, "Character appearance was rejected.");
        }

        if (!_classes.TryGet(classId, out var template) || template == null)
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.ClassNotSupported, "That class cannot be created.");
        if (!template.IsBase)
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, "Only a base class can be created.");
        if (!_allowedClasses.Contains(classId))
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.ClassNotSupported, "That class cannot be created.");
        if (race != template.Race)
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.RaceNotSupported, "Race does not match the class.");
        if (!_allowedRaces.Contains(template.Race))
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, "That race cannot be created.");

        // Ids come from a block reserved on the shared store: the zone allocates item ids concurrently, so a
        // login-local "next id" collides with zone-created items (character_items_pkey violation).
        int firstItemId = _store.ReserveItemObjectIds(StarterKitIdBlock);
        var inventory = _game.CreateStarterInventory(classId, firstItemId);
        long adena = Math.Max(0, _create.StartingAdena ?? _game.StarterKits.MobiusStartingAdena);
        if (adena > 0)
            inventory.Add(57, adena > int.MaxValue ? int.MaxValue : (int)adena);
        if (inventory.Items.Count == 0)
            return LobbyResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, $"Starter kit for class {classId} is empty.");
        var kit = CharacterInventory.Rows(inventory);
        if (kit.Any(i => i.ObjectId < firstItemId || i.ObjectId >= firstItemId + StarterKitIdBlock))
            throw new InvalidOperationException(
                $"Starter kit for class {classId} needs more than {StarterKitIdBlock} item ids; raise StarterKitIdBlock.");
        var now = _time.GetUtcNow();
        int level = Math.Max(1, _create.StartingLevel);
        int sp = Math.Max(0, _create.StartingSp);
        var status = _store.TryAddCharacter(
            account,
            name,
            template.ClassId,
            template.Race,
            sex,
            out var created,
            kit,
            createdAt: now,
            now: now,
            hairStyle: hairStyle,
            hairColor: hairColor,
            face: face,
            hasPosition: true,
            x: template.Spawns[0].X,
            y: template.Spawns[0].Y,
            z: template.Spawns[0].Z,
            level: level,
            maxHp: template.ModifiedHp(level),
            hp: template.ModifiedHp(level),
            maxMp: template.ModifiedMp(level),
            mp: template.ModifiedMp(level),
            sp: sp,
            adena: adena,
            title: "",
            maxCharacters: _create.CharMaxNumber);
        return status switch
        {
            CreateCharacterStatus.Ok when created != null =>
                RecordStarterKitLedger(created.Id, classId, inventory) is { } ledgerError
                    ? LobbyResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, ledgerError)
                    : StartTutorial(account, created) is { } tutorialError
                        ? LobbyResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, tutorialError)
                        : LobbyResult<CharacterRecord>.Success(
                            PersistInitialShortcuts(account, created.Id, classId, level, kit) ?? created),
            CreateCharacterStatus.NameTaken => LobbyResult<CharacterRecord>.Fail(LobbyProtocol.NameTaken, "That character name is already used."),
            CreateCharacterStatus.TooMany => LobbyResult<CharacterRecord>.Fail(
                LobbyProtocol.CharacterLimit,
                _create.CharMaxNumber > 0
                    ? $"An account can hold {_create.CharMaxNumber} characters."
                    : "Character limit reached."),
            CreateCharacterStatus.AccountMissing => LobbyResult<CharacterRecord>.Fail("auth_required", "Login required."),
            _ => LobbyResult<CharacterRecord>.Fail(LobbyProtocol.InvalidName, "Character name must be letters or digits.")
        };
    }

    public LobbyResult<IReadOnlyList<CharacterRecord>> List(string account)
    {
        if (!_store.AccountExists(account))
            return LobbyResult<IReadOnlyList<CharacterRecord>>.Fail("auth_required", "Login required.");
        return LobbyResult<IReadOnlyList<CharacterRecord>>.Success(_store.List(account, _time.GetUtcNow()));
    }

    public LobbyResult<HandoffTicket> Select(string account, int characterId, string? name = null, int slot = -1)
    {
        if (!_store.AccountExists(account))
            return LobbyResult<HandoffTicket>.Fail("auth_required", "Login required.");
        if (characterId <= 0 && string.IsNullOrWhiteSpace(name) && slot < 0)
            return LobbyResult<HandoffTicket>.Fail("bad_request", "Character id, name, or slot is required.");

        var now = _time.GetUtcNow();
        var character = Resolve(account, characterId, name, slot, now);
        if (character == null)
            return LobbyResult<HandoffTicket>.Fail(LobbyProtocol.CharacterNotFound, "Character was not found on this account.");
        if (character.IsPendingDelete)
            return LobbyResult<HandoffTicket>.Fail(LobbyProtocol.CharacterPendingDelete, "That character is pending deletion.");

        if (!_store.TrySetLastAccess(account, character.Id, now))
            return LobbyResult<HandoffTicket>.Fail(LobbyProtocol.CharacterNotFound, "Character was not found on this account.");

        return LobbyResult<HandoffTicket>.Success(_handoff.Issue(character, now));
    }

    public LobbyResult<CharacterDeleteOutcome> Delete(string account, int slot = -1, int characterId = 0)
    {
        if (!_store.AccountExists(account))
            return LobbyResult<CharacterDeleteOutcome>.Fail("auth_required", "Login required.");

        var now = _time.GetUtcNow();
        var character = Resolve(account, characterId, name: null, slot, now);
        if (character == null)
            return LobbyResult<CharacterDeleteOutcome>.Fail(LobbyProtocol.CharacterNotFound, "Character was not found on this account.");

        if (ClanDeleteBlock(character) is { } clanBlock)
            return LobbyResult<CharacterDeleteOutcome>.Fail(LobbyProtocol.DeleteFailed, clanBlock);

        int resolvedSlot = SlotOf(account, character.Id, now);
        bool hard = _deleteAfterDays == 0;
        // A character in a live session is refused with its own reason, so the player learns why instead of a generic
        // failure; the store decides inside the delete transaction, so the answer cannot race the session.
        if (_store.IsCharacterInSession(character.Id))
            return LobbyResult<CharacterDeleteOutcome>.Fail(
                LobbyProtocol.CharacterOnline, "Character is still in the world.");
        bool stored = hard
            ? _store.TryHardDelete(account, character.Id)
            : _store.TrySetDeleteAt(account, character.Id, now.AddDays(_deleteAfterDays));
        if (!stored)
            return LobbyResult<CharacterDeleteOutcome>.Fail(LobbyProtocol.DeleteFailed, "Character could not be deleted.");

        return LobbyResult<CharacterDeleteOutcome>.Success(new CharacterDeleteOutcome(
            resolvedSlot,
            character.Id,
            hard,
            _store.List(account, now)));
    }

    public LobbyResult<CharacterRestoreOutcome> Restore(string account, int slot = -1, int characterId = 0)
    {
        if (!_store.AccountExists(account))
            return LobbyResult<CharacterRestoreOutcome>.Fail("auth_required", "Login required.");

        var now = _time.GetUtcNow();
        var character = Resolve(account, characterId, name: null, slot, now);
        if (character == null)
            return LobbyResult<CharacterRestoreOutcome>.Fail(LobbyProtocol.CharacterNotFound, "Character was not found on this account.");

        if (character.IsPendingDelete && !_store.TryClearDeletion(account, character.Id))
            return LobbyResult<CharacterRestoreOutcome>.Fail(LobbyProtocol.DeleteFailed, "Character could not be restored.");

        int resolvedSlot = SlotOf(account, character.Id, now);
        var roster = _store.List(account, now);
        return LobbyResult<CharacterRestoreOutcome>.Success(new CharacterRestoreOutcome(resolvedSlot, character.Id, roster));
    }

    void EnsurePlaytestTemplates()
    {
        foreach (var (classId, race) in CharacterCreateOptions.PlaytestStarters)
        {
            if (!_classes.TryGet(classId, out var template) || template == null || !template.IsBase || template.Race != race)
                throw new InvalidDataException($"Interlude starter class {classId} (race {race}) is missing from the datapack.");
            if (template.Spawns.Count == 0 || template.MaxHp <= 0 || template.MaxMp <= 0)
                throw new InvalidDataException($"Interlude starter class {classId} has no level-1 stats or creation point.");
            _ = _game.StarterKits.ForClass(classId);
        }
    }

    string? StartTutorial(string account, CharacterRecord created) =>
        _store.TryReplaceQuests(account, created.Id, default, [new QuestSaveRow(TutorialScript.QuestId, (int)QuestPhase.Started, [])])
            ? null
            : $"Could not store the tutorial quest {TutorialScript.QuestId} for new character {created.Id}.";

    /// <summary>Writes Mobius default hotbar once at create. Failure is logged; creation still succeeds.</summary>
    CharacterRecord? PersistInitialShortcuts(string account, int characterId, int classId, int level, IReadOnlyList<StoredItem> items)
    {
        var rows = InitialShortcutApply.Build(_game, classId, level, items);
        if (rows.Count > 0 && !_store.TryReplaceShortcuts(account, characterId, default, rows))
            _warn($"initial shortcuts persist failed account={account} char={characterId} class={classId} count={rows.Count}");
        return _store.FindById(account, characterId);
    }

    string? RecordStarterKitLedger(int characterId, int classId, PlayerInventory inventory)
    {
        if (_ledger == null || _ledgerIds == null)
            return null;
        try
        {
            var result = StarterKitLedger.RecordCreateGrant(_ledger, _ledgerIds, characterId, classId, inventory, _time.GetUtcNow().ToUnixTimeMilliseconds());
            if (!result.Ok)
                return $"Starter kit ledger grant rejected: {result.Rejection}.";
        }
        catch (LedgerReconciliationException ex)
        {
            return ex.Message;
        }

        return null;
    }

    string? ClassifyName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return LobbyProtocol.NameTooLong;
        name = name.Trim();
        if (name.Length > 16)
            return LobbyProtocol.NameTooLong;
        if (!IsAsciiAlnum(name))
            return LobbyProtocol.InvalidName;
        foreach (string forbidden in _create.ForbiddenNames)
        {
            if (forbidden.Length > 0 && name.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                return LobbyProtocol.InvalidName;
        }

        try
        {
            if (!_create.NameTemplate.IsMatch(name))
                return LobbyProtocol.InvalidName;
        }
        catch (RegexMatchTimeoutException)
        {
            return LobbyProtocol.InvalidName;
        }

        return null;
    }

    static bool IsAsciiAlnum(string name)
    {
        foreach (char ch in name)
        {
            if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
                continue;
            return false;
        }

        return name.Length > 0;
    }

    static bool AppearanceOk(int sex, int hairStyle, int hairColor, int face)
    {
        if (face is < 0 or > 2 || hairColor is < 0 or > 3)
            return false;
        int maxStyle = sex == HumanClasses.SexFemale ? 6 : 4;
        return hairStyle >= 0 && hairStyle <= maxStyle;
    }

    static string NameMessage(string code) =>
        code == LobbyProtocol.NameTooLong
            ? "Character name must be 1-16 characters."
            : "Character name must be letters or digits.";

    CharacterRecord? Resolve(string account, int characterId, string? name, int slot, DateTimeOffset now)
    {
        var roster = _store.List(account, now);
        if (characterId > 0)
            return roster.FirstOrDefault(c => c.Id == characterId);
        if (!string.IsNullOrWhiteSpace(name))
            return roster.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (slot >= 0 && slot < roster.Count)
            return roster[slot];
        return null;
    }

    int SlotOf(string account, int characterId, DateTimeOffset now)
    {
        var roster = _store.List(account, now);
        for (int i = 0; i < roster.Count; i++)
        {
            if (roster[i].Id == characterId)
                return i;
        }

        return -1;
    }

    string? ClanDeleteBlock(CharacterRecord character)
    {
        if (character.ClanId == 0)
            return null;
        var clan = _store.FindClan(character.ClanId);
        if (clan != null && clan.LeaderId == character.Id)
            return "A clan leader cannot be deleted.";
        return "A clan member cannot be deleted.";
    }
}
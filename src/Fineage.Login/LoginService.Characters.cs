using System.Text.RegularExpressions;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Protocol;

namespace Fineage.Login;

public sealed partial class LoginService
{
    /// <summary>Item ids reserved per created character; the largest Interlude starter kit is far below this.</summary>
    internal const int StarterKitIdBlock = 64;

    public LoginResult<CharacterRecord> CreateHuman(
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
            return LoginResult<CharacterRecord>.Fail("auth_required", "Login required.");
        if (!_create.CreateAllowed)
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.CreateNotAllowed, "Character creation is turned off.");

        if (ClassifyName(name) is { } nameCode)
            return LoginResult<CharacterRecord>.Fail(nameCode, NameMessage(nameCode));
        if (sex is not (HumanClasses.SexMale or HumanClasses.SexFemale))
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.SexNotSupported, "Sex must be male or female.");
        if (!AppearanceOk(sex, hairStyle, hairColor, face))
        {
            _warn($"create appearance rejected account={account} sex={sex} hairStyle={hairStyle} hairColor={hairColor} face={face}");
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, "Character appearance was rejected.");
        }

        if (!_classes.TryGet(classId, out var template) || template == null)
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.ClassNotSupported, "That class cannot be created.");
        if (!template.IsBase)
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, "Only a base class can be created.");
        if (!_allowedClasses.Contains(classId))
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.ClassNotSupported, "That class cannot be created.");
        if (race != template.Race)
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.RaceNotSupported, "Race does not match the class.");
        if (!_allowedRaces.Contains(template.Race))
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, "That race cannot be created.");

        // Ids come from a block reserved on the shared store: the zone allocates item ids concurrently, so a
        // login-local "next id" collides with zone-created items (character_items_pkey violation).
        int firstItemId = _store.ReserveItemObjectIds(StarterKitIdBlock);
        var inventory = _game.CreateStarterInventory(classId, firstItemId);
        long adena = Math.Max(0, _create.StartingAdena ?? _game.StarterKits.MobiusStartingAdena);
        if (adena > 0)
            inventory.Add(57, adena > int.MaxValue ? int.MaxValue : (int)adena);
        if (inventory.Items.Count == 0)
            return LoginResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, $"Starter kit for class {classId} is empty.");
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
                    ? LoginResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, ledgerError)
                    : StartTutorial(account, created) is { } tutorialError
                        ? LoginResult<CharacterRecord>.Fail(LobbyProtocol.CreationFailed, tutorialError)
                        : LoginResult<CharacterRecord>.Success(created),
            CreateCharacterStatus.NameTaken => LoginResult<CharacterRecord>.Fail(LobbyProtocol.NameTaken, "That character name is already used."),
            CreateCharacterStatus.TooMany => LoginResult<CharacterRecord>.Fail(
                LobbyProtocol.CharacterLimit,
                _create.CharMaxNumber > 0
                    ? $"An account can hold {_create.CharMaxNumber} characters."
                    : "Character limit reached."),
            CreateCharacterStatus.AccountMissing => LoginResult<CharacterRecord>.Fail("auth_required", "Login required."),
            _ => LoginResult<CharacterRecord>.Fail(LobbyProtocol.InvalidName, "Character name must be letters or digits.")
        };
    }

    /// <summary>Null on success; otherwise a create failure message (ledger reconciliation is not a silent fallback).</summary>
    /// <summary>
    /// Mobius <c>CharacterCreate.initNewChar</c> → <c>startTutorialQuest</c>: the new character carries the hidden
    /// Q255 Tutorial state (STARTED, no vars), which the zone's enter world (<c>UC</c>) drives from then on.
    /// </summary>
    string? StartTutorial(string account, CharacterRecord created) =>
        _store.TryReplaceQuests(account, created.Id, default, [new QuestSaveRow(TutorialScript.QuestId, (int)QuestPhase.Started, [])])
            ? null
            : $"Could not store the tutorial quest {TutorialScript.QuestId} for new character {created.Id}.";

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

    public LoginResult<IReadOnlyList<CharacterRecord>> List(string account)
    {
        if (!_store.AccountExists(account))
            return LoginResult<IReadOnlyList<CharacterRecord>>.Fail("auth_required", "Login required.");
        return LoginResult<IReadOnlyList<CharacterRecord>>.Success(_store.List(account, _time.GetUtcNow()));
    }

    /// <summary>Id when <paramref name="characterId"/> is positive, otherwise name, otherwise slot. Slot −1 means unspecified.</summary>
    public LoginResult<HandoffTicket> Select(string account, int characterId, string? name = null, int slot = -1)
    {
        if (!_store.AccountExists(account))
            return LoginResult<HandoffTicket>.Fail("auth_required", "Login required.");
        if (characterId <= 0 && string.IsNullOrWhiteSpace(name) && slot < 0)
            return LoginResult<HandoffTicket>.Fail("bad_request", "Character id, name, or slot is required.");

        var now = _time.GetUtcNow();
        var character = Resolve(account, characterId, name, slot, now);
        if (character == null)
            return LoginResult<HandoffTicket>.Fail(LobbyProtocol.CharacterNotFound, "Character was not found on this account.");
        if (character.IsPendingDelete)
            return LoginResult<HandoffTicket>.Fail(LobbyProtocol.CharacterPendingDelete, "That character is pending deletion.");

        if (!_store.TrySetLastAccess(account, character.Id, now))
            return LoginResult<HandoffTicket>.Fail(LobbyProtocol.CharacterNotFound, "Character was not found on this account.");

        return LoginResult<HandoffTicket>.Success(_handoff.Issue(character, now));
    }

    public LoginResult<CharacterDeleteOutcome> Delete(string account, int slot = -1, int characterId = 0)
    {
        if (!_store.AccountExists(account))
            return LoginResult<CharacterDeleteOutcome>.Fail("auth_required", "Login required.");

        var now = _time.GetUtcNow();
        var character = Resolve(account, characterId, name: null, slot, now);
        if (character == null)
            return LoginResult<CharacterDeleteOutcome>.Fail(LobbyProtocol.CharacterNotFound, "Character was not found on this account.");

        if (ClanDeleteBlock(character) is { } clanBlock)
            return LoginResult<CharacterDeleteOutcome>.Fail(LobbyProtocol.DeleteFailed, clanBlock);

        int resolvedSlot = SlotOf(account, character.Id, now);
        bool hard = _deleteAfterDays == 0;
        // A character in a live session is refused with its own reason, so the player learns why instead of a generic
        // failure; the store decides inside the delete transaction, so the answer cannot race the session.
        if (_store.IsCharacterInSession(character.Id))
            return LoginResult<CharacterDeleteOutcome>.Fail(
                LobbyProtocol.CharacterOnline, "Character is still in the world.");
        bool stored = hard
            ? _store.TryHardDelete(account, character.Id)
            : _store.TrySetDeleteAt(account, character.Id, now.AddDays(_deleteAfterDays));
        if (!stored)
            return LoginResult<CharacterDeleteOutcome>.Fail(LobbyProtocol.DeleteFailed, "Character could not be deleted.");

        return LoginResult<CharacterDeleteOutcome>.Success(new CharacterDeleteOutcome(
            resolvedSlot,
            character.Id,
            hard,
            _store.List(account, now)));
    }

    /// <summary>Clears a delete timer. An unknown slot or id fails with <see cref="LobbyProtocol.CharacterNotFound"/>; the login session does not send that on the wire.</summary>
    public LoginResult<IReadOnlyList<CharacterRecord>> Restore(string account, int slot = -1, int characterId = 0)
    {
        if (!_store.AccountExists(account))
            return LoginResult<IReadOnlyList<CharacterRecord>>.Fail("auth_required", "Login required.");

        var now = _time.GetUtcNow();
        var character = Resolve(account, characterId, name: null, slot, now);
        if (character == null)
            return LoginResult<IReadOnlyList<CharacterRecord>>.Fail(LobbyProtocol.CharacterNotFound, "Character was not found on this account.");

        if (character.IsPendingDelete && !_store.TryClearDeletion(account, character.Id))
            return LoginResult<IReadOnlyList<CharacterRecord>>.Fail(LobbyProtocol.DeleteFailed, "Character could not be restored.");

        return LoginResult<IReadOnlyList<CharacterRecord>>.Success(_store.List(account, now));
    }

    /// <summary>Character id with the greatest <see cref="CharacterRecord.LastAccess"/>, or 0 when nobody has played.</summary>
    public static int LastPlayedId(IReadOnlyList<CharacterRecord> characters) =>
        LobbyRoster.LastPlayedId(characters);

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

    /// <summary>
    /// Mobius refuses a clan member (reason 2) and a clan leader (reason 3).
    /// Null allows the delete.
    /// </summary>
    string? ClanDeleteBlock(CharacterRecord character)
    {
        if (character.ClanId == 0)
            return null;
        var clan = _store.FindClan(character.ClanId);
        if (clan != null && clan.LeaderId == character.Id)
            return "A clan leader cannot be deleted.";
        return "A clan member cannot be deleted.";
    }

    /// <summary>Register when the account is new, create the Human when missing, then select.</summary>
    public LoginResult<HandoffTicket> Play(string account, string password, string name, int classId)
    {
        LoginResult<string> session = _store.AccountExists(account)
            ? Login(account, password, LoginCliPeer.Loopback)
            : Register(account, password);
        if (!session.Ok || session.Value == null)
            return session.Forward<HandoffTicket>();

        string canonical = session.Value;
        var existing = _store.FindByName(canonical, name);
        if (existing == null)
        {
            var created = CreateHuman(canonical, name, classId);
            if (!created.Ok || created.Value == null)
                return created.Forward<HandoffTicket>();
            existing = created.Value;
        }
        else if (existing.ClassId != classId)
        {
            return LoginResult<HandoffTicket>.Fail(
                "class_mismatch",
                "That character already exists with a different class.");
        }

        return Select(canonical, existing.Id);
    }
}

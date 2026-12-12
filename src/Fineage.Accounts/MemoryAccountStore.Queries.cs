using System.Text.Json;
using System.Text.Json.Serialization;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Quests;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    /// <summary>
    /// The store's single delete path (Mobius <c>GameClient.deleteCharByObjId</c>): character, pets and wedding rows go,
    /// and the delete is recorded in the <c>character_deleted</c> outbox so the zone closes the ledger containers.
    /// <para>
    /// A character in a live session is refused: Mobius deletes an offline character, and a session still attached would
    /// keep writing rows this call just removed.
    /// </para>
    /// </summary>
    public bool TryHardDelete(string account, int characterId)
    {
        using (EnterStore())
            return DeleteCharacterLocked(account, characterId, publish: true);
    }

    /// <summary>
    /// Removes the character from memory without publishing anything: no outbox row and no snapshot emission. The
    /// durable store calls this after its own delete transaction committed, because that transaction is the one place a
    /// delete is recorded (see <see cref="PostgresAccountStore.TryHardDelete"/>). Two recorders would be two paths.
    /// </summary>
    public bool RemoveCharacterWithoutPublishing(string account, int characterId)
    {
        using (EnterStore())
            return DeleteCharacterLocked(account, characterId, publish: false);
    }

    bool DeleteCharacterLocked(string account, int characterId, bool publish)
    {
        var row = FindAccount(account);
        var character = row?.Characters.FirstOrDefault(c => c.Id == characterId);
        if (row == null || character == null || character.ClanId != 0)
            return false;
        if (_data.Clans.Any(c => c.Members.Any(m => m.CharacterId == characterId)))
            return false;
        if (publish && IsCharacterInSessionLocked(characterId))
            return false;

        row.Characters.Remove(character);
        _data.Pets.RemoveAll(p => p.OwnerCharacterId == characterId);
        _data.WeddingCouples.RemoveAll(c => c.Player1Id == characterId || c.Player2Id == characterId);
        if (publish)
        {
            // Same transaction semantics as the durable store: the event is the queue the zone drains.
            _data.CharacterDeleted.Add(new CharacterDeletedEvent(NextCharacterDeletedEventId(), characterId));
            Save();
        }

        return true;
    }

    long NextCharacterDeletedEventId() => ++_data.NextCharacterDeletedEventId;

    /// <inheritdoc />
    public IReadOnlyList<CharacterDeletedEvent> ListCharacterDeletedEvents()
    {
        using (EnterStore())
            return _data.CharacterDeleted.OrderBy(deleted => deleted.EventId).ToList();
    }

    /// <inheritdoc />
    public int CommitCharacterDeletedClosures(
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyList<CharacterDeletedEvent> events)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
            return 0;
        // The memory journal already stores what it appends, so its hand-off is empty and nothing is written here.
        if (entries.Count > 0)
            throw new InvalidOperationException(
                $"memory account store cannot write {entries.Count} ledger entries; the zone journals them itself");
        using (EnterStore())
        {
            var handled = events.Select(e => e.EventId).ToHashSet();
            _data.CharacterDeleted.RemoveAll(e => handled.Contains(e.EventId));
            Save();
            return handled.Count;
        }
    }

    /// <inheritdoc />
    public bool TryClaimCharacterSession(string account, int characterId, string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            long now = NowUnixMs();
            if (character.SessionOwner is { } held && held != owner
                && now - character.SessionHeartbeatMs < CharacterSessionLease.LengthMs)
                return false;
            character.SessionOwner = owner;
            character.SessionHeartbeatMs = now;
            Save();
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryRefreshCharacterSession(string account, int characterId, string owner)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null || character.SessionOwner != owner)
                return false;
            character.SessionHeartbeatMs = NowUnixMs();
            Save();
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryReleaseCharacterSession(string account, int characterId, string owner)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null || character.SessionOwner != owner)
                return false;
            character.SessionOwner = null;
            character.SessionHeartbeatMs = 0;
            Save();
            return true;
        }
    }

    /// <inheritdoc />
    public bool IsCharacterInSession(int characterId)
    {
        using (EnterStore())
            return IsCharacterInSessionLocked(characterId);
    }

    bool IsCharacterInSessionLocked(int characterId)
    {
        long now = NowUnixMs();
        foreach (var account in _data.Accounts)
        {
            foreach (var character in account.Characters)
            {
                if (character.Id != characterId || character.SessionOwner == null)
                    continue;
                return now - character.SessionHeartbeatMs < CharacterSessionLease.LengthMs;
            }
        }

        return false;
    }

    /// <summary>The store's clock: the lease is stamped and judged on it, never on a caller's clock.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    long NowUnixMs() => Clock().ToUnixTimeMilliseconds();

    /// <inheritdoc />
    public int ReleaseSessionLeases(IReadOnlyList<string> owners)
    {
        ArgumentNullException.ThrowIfNull(owners);
        if (owners.Count == 0)
            return 0;
        var drop = owners.ToHashSet(StringComparer.Ordinal);
        using (EnterStore())
        {
            int released = 0;
            foreach (var character in _data.Accounts.SelectMany(account => account.Characters))
            {
                if (character.SessionOwner == null || !drop.Contains(character.SessionOwner))
                    continue;
                character.SessionOwner = null;
                character.SessionHeartbeatMs = 0;
                released++;
            }

            if (released > 0)
                Save();
            return released;
        }
    }


    public CharacterRecord? FindById(string account, int characterId)
    {
        using (EnterStore())
        {
            var row = FindAccount(account);
            var character = row?.Characters.FirstOrDefault(c => c.Id == characterId);
            return character == null || row == null ? null : ToRecord(row.Name, character);
        }
    }

    public CharacterRecord? FindByName(string account, string name)
    {
        using (EnterStore())
        {
            var row = FindAccount(account);
            if (row == null)
                return null;
            var character = row.Characters.FirstOrDefault(c =>
                string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
            return character == null ? null : ToRecord(row.Name, character);
        }
    }

    public IReadOnlyList<CharacterRecord> List(string account) => List(account, DateTimeOffset.UtcNow);

    public IReadOnlyList<CharacterRecord> ListAllCharacters()
    {
        using (EnterStore())
        {
            return _data.Accounts
                .SelectMany(account => account.Characters.Select(character => ToRecord(account.Name, character)))
                .OrderBy(character => character.Id)
                .ToList();
        }
    }

    public IReadOnlyList<int> ListCharacterIds()
    {
        using (EnterStore())
        {
            return _data.Accounts
                .SelectMany(account => account.Characters.Select(character => character.Id))
                .Order()
                .ToList();
        }
    }

    public IReadOnlyList<int> ListPetIds()
    {
        using (EnterStore())
            return _data.Pets.Select(pet => pet.ControlObjectId).Order().ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredPet> ListAllPets()
    {
        using (EnterStore())
            return _data.Pets.OrderBy(pet => pet.ControlObjectId).ToList();
    }

    public IReadOnlyList<CharacterRecord> List(string account, DateTimeOffset now)
    {
        PurgeExpiredDeletions(account, now);
        using (EnterStore())
        {
            var row = FindAccount(account);
            return row == null ? [] : Ordered(row);
        }
    }

    /// <summary>
    /// Hard-deletes every character on the account whose delete timer has passed, through this store's delete path.
    /// <para>
    /// The timer used to expire only in memory when the roster was read: the rows survived in SQL and the ledger kept
    /// projecting a character nobody could play. The durable store repeats this over its own delete path, because
    /// re-hydrating from SQL would otherwise bring the expired character straight back.
    /// </para>
    /// <para>
    /// Deleting while listing is the original behavior: Mobius <c>CharSelectionInfo.restoreChar</c> calls
    /// <c>GameClient.deleteCharByObjId</c> for a character whose delete time has passed
    /// (ref/mobius-ct0-interlude/.../serverpackets/CharSelectionInfo.java:244).
    /// </para>
    /// </summary>
    void PurgeExpiredDeletions(string account, DateTimeOffset now)
    {
        foreach (int id in ExpiredForDeletion(account, now))
        {
            if (!TryHardDelete(account, id))
                FineageLogging.Write("accounts", "warning", "character_purge_refused",
                    ("account", account), ("character", id));
        }
    }

    /// <summary>Unlocked characters of the account whose delete time has passed.</summary>
    internal IReadOnlyList<int> ExpiredForDeletion(string account, DateTimeOffset now)
    {
        using (EnterStore())
        {
            var row = FindAccount(account);
            if (row == null)
                return [];
            return row.Characters
                .Where(character => character.ClanId == 0 && character.DeleteAt is { } at && at < now)
                .Select(character => character.Id)
                .ToList();
        }
    }

    CharacterDto? FindCharacter(string account, int characterId) =>
        FindAccount(account)?.Characters.FirstOrDefault(c => c.Id == characterId);

    static List<CharacterRecord> Ordered(AccountDto row) =>
        row.Characters
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => ToRecord(row.Name, c))
            .ToList();

    AccountDto? FindAccount(string account)
    {
        if (string.IsNullOrWhiteSpace(account))
            return null;
        string key = account.Trim();
        return _data.Accounts.FirstOrDefault(a =>
            string.Equals(a.Name, key, StringComparison.OrdinalIgnoreCase));
    }

    AccountDto? FindByEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return null;
        string key = email.Trim();
        return _data.Accounts.FirstOrDefault(a =>
            !string.IsNullOrEmpty(a.Email) &&
            string.Equals(a.Email, key, StringComparison.OrdinalIgnoreCase));
    }

    bool NameTaken(string name) =>
        _data.Accounts.Any(a => a.Characters.Any(c =>
            string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)));

    ClanDto? FindClanDto(string name) =>
        _data.Clans.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
}

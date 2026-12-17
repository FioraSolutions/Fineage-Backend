using System.Text.Json;
using System.Text.Json.Serialization;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Quests;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    public CreateCharacterStatus TryAddCharacter(
        string account,
        string name,
        int classId,
        int race,
        int sex,
        out CharacterRecord? created,
        IReadOnlyList<StoredItem>? items = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? now = null,
        int hairStyle = 0,
        int hairColor = 0,
        int face = 0,
        bool hasPosition = false,
        int x = 0,
        int y = 0,
        int z = 0,
        int level = 1,
        int maxHp = 0,
        int hp = 0,
        int maxMp = 0,
        int mp = 0,
        int sp = 0,
        long adena = 0,
        string title = "",
        int? maxCharacters = null)
    {
        created = null;
        if (!NameRules.IsCharacterName(name))
            return CreateCharacterStatus.InvalidName;
        name = name.Trim();
        if (items != null)
            CharacterInventory.Validate(items);

        // A timer that already passed frees its slot and its name through the delete path, not a silent removal.
        if (now is { } purgeAt)
            PurgeExpiredDeletions(account, purgeAt);

        using (EnterStore())
        {
            var row = FindAccount(account);
            if (row == null)
                return CreateCharacterStatus.AccountMissing;
            int cap = maxCharacters ?? HumanClasses.MaxCharactersPerAccount;
            if (cap > 0 && row.Characters.Count >= cap)
                return CreateCharacterStatus.TooMany;
            if (NameTaken(name))
                return CreateCharacterStatus.NameTaken;

            if (_data.NextCharacterId >= NpcObjectIdAllocator.LegacyFirst)
            {
                throw new InvalidOperationException(
                    $"Character id {_data.NextCharacterId} would enter the NPC object id range at {NpcObjectIdAllocator.LegacyFirst}.");
            }

            var character = new CharacterDto
            {
                Id = _data.NextCharacterId++,
                Name = name,
                ClassId = classId,
                Race = race,
                Sex = sex,
                Level = level,
                HairStyle = hairStyle,
                HairColor = hairColor,
                Face = face,
                HasPosition = hasPosition,
                X = x,
                Y = y,
                Z = z,
                MaxHp = maxHp,
                Hp = hp,
                MaxMp = maxMp,
                Mp = mp,
                Sp = sp,
                Adena = adena,
                Title = title ?? "",
                Items = CopyItemsAssigningIds(items, releaseObjectIds: null),
                Newbie = row.Characters.Count == 0,
                CreatedAt = createdAt ?? DateTimeOffset.UtcNow
            };
            row.Characters.Add(character);
            Save();
            created = ToRecord(row.Name, character);
            return CreateCharacterStatus.Ok;
        }
    }

    public bool TryReplaceItems(string account, int characterId, IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CharacterInventory.Validate(items);
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            var release = ObjectIdSet(character.Items);
            character.Items = CopyItemsAssigningIds(items, release);
            Save();
            return true;
        }
    }

    public bool TryReplaceWarehouse(string account, int characterId, IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CharacterInventory.Validate(items);
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            var release = ObjectIdSet(character.Warehouse);
            character.Warehouse = CopyItemsAssigningIds(items, release);
            Save();
            return true;
        }
    }

    public bool TryReplaceFreight(string account, int characterId, IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CharacterInventory.Validate(items);
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            var release = ObjectIdSet(character.Freight);
            character.Freight = CopyItemsAssigningIds(items, release);
            Save();
            return true;
        }
    }

    public void CommitEconomy(
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyList<EconomyBagWrite> bags,
        IReadOnlyList<WorldStateDocument>? worldState = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(bags);
        if (entries.Count > 0)
            throw new InvalidOperationException(
                $"memory account store cannot commit {entries.Count} ledger entries; those entries stay in the memory journal until a database commit writes them with the bags");
        foreach (var document in worldState ?? [])
            document.Validate();
        if (bags.Count == 0 && worldState is not { Count: > 0 })
            return;
        using var _ = EnterStore();

        // Apply every container, and put the previous rows back if a later write throws.
        var undo = new List<Action>();
        try
        {
            foreach (var bag in bags)
            {
                var current = FindById(bag.Account, bag.CharacterId)
                    ?? throw new InvalidOperationException(
                        $"item replace failed character={bag.CharacterId} account={bag.Account}: character missing");
                ReplaceContainer(bag.Account, bag.CharacterId, bag.Inventory, current.Items, TryReplaceItems, undo);
                ReplaceContainer(bag.Account, bag.CharacterId, bag.Warehouse, current.Warehouse, TryReplaceWarehouse, undo);
                ReplaceContainer(bag.Account, bag.CharacterId, bag.Freight, current.Freight, TryReplaceFreight, undo);
            }
        }
        catch
        {
            for (int i = undo.Count - 1; i >= 0; i--)
                undo[i]();
            throw;
        }

        // Validated above and nothing below can fail: the documents land with the bags or, when a bag threw, not at all.
        if (worldState is { Count: > 0 })
        {
            foreach (var document in worldState)
                ApplyWorldStateLocked(document);
            Save();
        }
    }

    void ReplaceContainer(
        string account,
        int characterId,
        IReadOnlyList<StoredItem>? next,
        IReadOnlyList<StoredItem>? previous,
        Func<string, int, IReadOnlyList<StoredItem>, bool> replace,
        List<Action> undo)
    {
        if (next == null)
            return;
        var prior = previous ?? [];
        if (!replace(account, characterId, next))
            throw new InvalidOperationException(
                $"item replace failed character={characterId} account={account} items={next.Count}");
        undo.Add(() => replace(account, characterId, prior));
    }

    public bool TrySavePresence(
        string account,
        int characterId,
        AccountSessionFence fence,
        int x,
        int y,
        int z,
        DateTimeOffset? lastAccess)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null || !CharacterFenceMatches(character, fence))
                return false;
            character.HasPosition = true;
            character.X = x;
            character.Y = y;
            character.Z = z;
            if (lastAccess is { } access && access > character.LastAccess)
                character.LastAccess = access;
            Save();
            return true;
        }
    }

    public bool TrySaveVitals(string account, int characterId, int hp, int mp, int cp)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.Hp = hp;
            character.Mp = mp;
            character.Cp = cp;
            Save();
            return true;
        }
    }

    public bool TrySaveProgress(string account, int characterId, int level, long exp, int sp, int maxHp, int hp, int maxMp, int mp, int maxCp, int cp)
    {
        if (level < 1 || exp < 0 || sp < 0 || maxHp < 0 || hp < 0 || maxMp < 0 || mp < 0 || maxCp < 0 || cp < 0)
            return false;
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.Level = level;
            character.Exp = exp;
            character.Sp = sp;
            character.MaxHp = maxHp;
            character.Hp = hp;
            character.MaxMp = maxMp;
            character.Mp = mp;
            character.MaxCp = maxCp;
            character.Cp = cp;
            Save();
            return true;
        }
    }

    public bool TrySaveClass(string account, int characterId, int classId)
    {
        if (classId < 0)
            return false;
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.ClassId = classId;
            Save();
            return true;
        }
    }

    public bool TrySaveClassState(string account, int characterId, CharacterClassState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.ClassState = state.Clone();
            Save();
            return true;
        }
    }

    public bool TrySaveHenna(string account, int characterId, int dye1, int dye2, int dye3)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.HennaDye1 = Math.Max(0, dye1);
            character.HennaDye2 = Math.Max(0, dye2);
            character.HennaDye3 = Math.Max(0, dye3);
            Save();
            return true;
        }
    }

    public bool TrySaveDeathPenalty(string account, int characterId, int level)
    {
        if (level < 0)
            return false;
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.DeathPenaltyLevel = level;
            Save();
            return true;
        }
    }

    public bool TrySaveKarmaPk(string account, int characterId, int karma, int pkKills, int pvpKills)
    {
        if (karma < 0 || pkKills < 0 || pvpKills < 0)
            return false;
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.Karma = karma;
            character.PkKills = pkKills;
            character.PvpKills = pvpKills;
            Save();
            return true;
        }
    }
}

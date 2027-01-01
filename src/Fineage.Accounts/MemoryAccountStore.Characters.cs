using System.Text.Json;
using System.Text.Json.Serialization;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Punishment;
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

    public EconomyCommitResult CommitEconomy(
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyList<EconomyBagWrite> bags,
        IReadOnlyList<WorldStateDocument>? worldState = null,
        IReadOnlyList<EconomyPetBagWrite>? petBags = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(bags);
        petBags ??= [];
        if (entries.Count > 0)
            throw new InvalidOperationException(
                $"memory account store cannot commit {entries.Count} ledger entries; those entries stay in the memory journal until a database commit writes them with the bags");
        foreach (var document in worldState ?? [])
            document.Validate();
        if (bags.Count == 0 && worldState is not { Count: > 0 } && petBags.Count == 0)
            return EconomyCommitResult.Ok;
        using var _ = EnterStore();

        var leaseBags = new List<EconomyBagWrite>(bags.Count);
        var superseded = new List<int>();
        foreach (var bag in bags)
        {
            bool touches = bag.Inventory != null || bag.Warehouse != null || bag.Freight != null;
            if (!touches)
                continue;
            if (bag.SessionFence.IsValid)
                leaseBags.Add(bag);
            // Invalid fence: offline evict/handoff bag; applied below without lease refresh (#1581).
        }

        long leaseRefreshStart = System.Diagnostics.Stopwatch.GetTimestamp();
        RefreshAccountSessionLeasesBatch(leaseBags);
        Fineage.Protocol.Telemetry.FineageTelemetry.StageMilliseconds.Record(
            System.Diagnostics.Stopwatch.GetElapsedTime(leaseRefreshStart).TotalMilliseconds,
            new KeyValuePair<string, object?>("stage", "commands.flush_dirty_inventory.lease_refresh"));
        foreach (var bag in leaseBags)
        {
            string loginAccount = AccountLoginNames.Require(bag.Account);
            if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row)
                || row.SessionId != bag.SessionFence.SessionId
                || row.Generation != bag.SessionFence.Generation)
            {
                superseded.Add(bag.CharacterId);
                continue;
            }

            var character = FindCharacter(bag.Account, bag.CharacterId)
                ?? throw new EconomyCharacterCommitException(
                    bag.CharacterId,
                    $"item replace failed character={bag.CharacterId} account={bag.Account}: character missing");
            if (!CharacterWriteAllowed(character, bag.SessionFence))
            {
                throw new EconomyCharacterCommitException(
                    bag.CharacterId,
                    $"session fence rejected economy commit character={bag.CharacterId} account={bag.Account}");
            }
        }

        if (superseded.Count > 0)
            throw new EconomyFenceSupersededException(superseded);

        foreach (var petBag in petBags)
        {
            if (petBag.DeletePetRow || petBag.UpsertRow != null || petBag.Items != null)
                ValidatePetEconomyFence(petBag, superseded);
        }

        if (superseded.Count > 0)
            throw new EconomyFenceSupersededException(superseded);

        // Apply every container, and put the previous rows back if a later write throws.
        var undo = new List<Action>();
        try
        {
            foreach (var bag in bags)
            {
                var current = FindById(bag.Account, bag.CharacterId)
                    ?? throw new InvalidOperationException(
                        $"item replace failed character={bag.CharacterId} account={bag.Account}: character missing");
                AccountSessionFence fence = bag.SessionFence;
                if (!TryApplyBagReplace(bag, fence, current, undo) && fence.IsValid)
                {
                    for (int i = undo.Count - 1; i >= 0; i--)
                        undo[i]();
                    throw new EconomyFenceSupersededException([bag.CharacterId]);
                }
            }

            foreach (var petBag in petBags)
            {
                if (petBag.DeletePetRow)
                {
                    int index = _data.Pets.FindIndex(p => p.ControlObjectId == petBag.ControlObjectId);
                    StoredPet? prior = index >= 0 ? _data.Pets[index] : null;
                    if (index >= 0)
                        _data.Pets.RemoveAt(index);
                    undo.Add(() =>
                    {
                        if (prior != null)
                            _data.Pets.Add(prior);
                    });
                    continue;
                }

                StoredPet? row = petBag.UpsertRow;
                if (row == null && petBag.Items != null)
                {
                    throw new InvalidOperationException(
                        $"economy pet bag control={petBag.ControlObjectId} missing {nameof(EconomyPetBagWrite.UpsertRow)}");
                }

                if (row == null)
                    continue;
                int petIndex = _data.Pets.FindIndex(p => p.ControlObjectId == petBag.ControlObjectId);
                var items = (row.Items ?? []).ToArray();
                if (petIndex >= 0)
                {
                    var prior = _data.Pets[petIndex];
                    _data.Pets[petIndex] = petBag.ReplaceFullPetRow
                        ? row with { Items = items }
                        : prior with { OwnerCharacterId = petBag.OwnerCharacterId, Items = items };
                    petBag.EconomyInsertedNewRow = false;
                    undo.Add(() => _data.Pets[petIndex] = prior);
                }
                else
                {
                    _data.Pets.Add(row with { Items = items });
                    petBag.EconomyInsertedNewRow = true;
                    undo.Add(() => _data.Pets.RemoveAll(p => p.ControlObjectId == petBag.ControlObjectId));
                }

                BumpNextItemObjectIdFromItems(items);
            }
        }
        catch
        {
            for (int i = undo.Count - 1; i >= 0; i--)
                undo[i]();
            throw;
        }

        // Validated above and nothing below can fail: the documents land with the bags or, when a bag threw, not at all.
        if (worldState is { Count: > 0 } || petBags.Count > 0)
        {
            if (worldState is { Count: > 0 })
            {
                foreach (var document in worldState)
                    ApplyWorldStateLocked(document);
            }
            Save();
        }

        return EconomyCommitResult.Ok;
    }

    /// <summary>Mirror Postgres <see cref="Persistence.PostgresAccountStore.CommitEconomy"/> pet-bag fence checks (#1581).</summary>
    void ValidatePetEconomyFence(EconomyPetBagWrite petBag, List<int> superseded)
    {
        if (!petBag.SessionFence.IsValid)
            return;
        string loginAccount = AccountLoginNames.Require(petBag.Account);
        if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row)
            || row.SessionId != petBag.SessionFence.SessionId
            || row.Generation != petBag.SessionFence.Generation)
        {
            if (!superseded.Contains(petBag.OwnerCharacterId))
                superseded.Add(petBag.OwnerCharacterId);
            return;
        }

        var character = FindCharacter(petBag.Account, petBag.OwnerCharacterId);
        if (!CharacterWriteAllowed(character, petBag.SessionFence))
        {
            if (!superseded.Contains(petBag.OwnerCharacterId))
                superseded.Add(petBag.OwnerCharacterId);
        }
    }

    void BumpNextItemObjectIdFromItems(IReadOnlyList<StoredItem> items)
    {
        foreach (var item in items)
        {
            if (item.ObjectId >= _data.NextItemObjectId)
                _data.NextItemObjectId = checked(item.ObjectId + 1);
        }
    }

    bool TryApplyBagReplace(
        EconomyBagWrite bag,
        AccountSessionFence fence,
        CharacterRecord current,
        List<Action> undo)
    {
        bool any = false;
        if (bag.Inventory != null)
        {
            if (!ReplaceContainer(bag.Account, bag.CharacterId, fence, bag.Inventory, current.Items, TryReplaceItems, undo))
                return false;
            any = true;
        }

        if (bag.Warehouse != null)
        {
            if (!ReplaceContainer(bag.Account, bag.CharacterId, fence, bag.Warehouse, current.Warehouse, TryReplaceWarehouse, undo))
                return false;
            any = true;
        }

        if (bag.Freight != null)
        {
            if (!ReplaceContainer(bag.Account, bag.CharacterId, fence, bag.Freight, current.Freight, TryReplaceFreight, undo))
                return false;
            any = true;
        }

        return any || bag.Inventory == null && bag.Warehouse == null && bag.Freight == null;
    }

    bool ReplaceContainer(
        string account,
        int characterId,
        AccountSessionFence fence,
        IReadOnlyList<StoredItem>? next,
        IReadOnlyList<StoredItem>? previous,
        Func<string, int, AccountSessionFence, IReadOnlyList<StoredItem>, bool> replace,
        List<Action> undo)
    {
        if (next == null)
            return true;
        var prior = previous ?? [];
        if (!replace(account, characterId, fence, next))
            return false;
        undo.Add(() => replace(account, characterId, fence, prior));
        return true;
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
            if (!CharacterWriteAllowed(character, fence))
                return false;
            character!.HasPosition = true;
            character.X = x;
            character.Y = y;
            character.Z = z;
            if (lastAccess is { } access && access > character.LastAccess)
                character.LastAccess = access;
            Save();
            return true;
        }
    }

}

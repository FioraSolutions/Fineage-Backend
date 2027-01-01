using Fineage.Game;
using Fineage.Game.Quests;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    /// <summary>Prepared item container replace for SQL-first durable writes (<see cref="PostgresAccountStore"/>).</summary>
    internal readonly record struct PreparedItemContainerReplace(
        List<StoredItemDto> Items,
        AccountSessionFence Fence,
        int NextCharacterId,
        int NextClanId,
        int NextItemObjectId,
        bool ItemObjectIdCounterAdvanced);

    internal enum PreparedItemContainerKind
    {
        Inventory,
        Warehouse,
        Freight,
    }

    internal IReadOnlyList<StoredItem> MaterializePreparedItems(PreparedItemContainerReplace prepared) =>
        MaterializeItems(prepared.Items);

    static IReadOnlyList<StoredItem> MaterializeItems(IReadOnlyList<StoredItemDto> items) =>
        items.Select(d => new StoredItem(
            d.ItemId,
            d.Count,
            d.EquippedSlot,
            d.EnchantLevel,
            d.ObjectId,
            d.CustomType1,
            d.CustomType2,
            d.Option1,
            d.Option2)).ToList();

    internal bool TryPrepareReplaceItems(
        string account,
        int characterId,
        AccountSessionFence fence,
        IReadOnlyList<StoredItem> items,
        out PreparedItemContainerReplace prepared) =>
        TryPrepareReplaceContainer(account, characterId, fence, items, c => c.Items, out prepared);

    internal bool TryPrepareReplaceWarehouse(
        string account,
        int characterId,
        AccountSessionFence fence,
        IReadOnlyList<StoredItem> items,
        out PreparedItemContainerReplace prepared) =>
        TryPrepareReplaceContainer(account, characterId, fence, items, c => c.Warehouse, out prepared);

    internal bool TryPrepareReplaceFreight(
        string account,
        int characterId,
        AccountSessionFence fence,
        IReadOnlyList<StoredItem> items,
        out PreparedItemContainerReplace prepared) =>
        TryPrepareReplaceContainer(account, characterId, fence, items, c => c.Freight, out prepared);

    internal bool TryApplyPreparedItemContainer(
        string account,
        int characterId,
        PreparedItemContainerReplace prepared,
        PreparedItemContainerKind kind,
        bool emitSnapshot = false)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (!CharacterWriteAllowed(character, prepared.Fence))
                return false;

            switch (kind)
            {
                case PreparedItemContainerKind.Inventory:
                    character!.Items = prepared.Items;
                    break;
                case PreparedItemContainerKind.Warehouse:
                    character!.Warehouse = prepared.Items;
                    break;
                case PreparedItemContainerKind.Freight:
                    character!.Freight = prepared.Items;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
            }

            if (prepared.ItemObjectIdCounterAdvanced)
                _data.NextItemObjectId = prepared.NextItemObjectId;
            Save(emitSnapshot);
            return true;
        }
    }

    bool TryPrepareReplaceContainer(
        string account,
        int characterId,
        AccountSessionFence fence,
        IReadOnlyList<StoredItem> items,
        Func<CharacterDto, List<StoredItemDto>?> current,
        out PreparedItemContainerReplace prepared)
    {
        ArgumentNullException.ThrowIfNull(items);
        CharacterInventory.Validate(items);
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (!CharacterWriteAllowed(character, fence))
            {
                prepared = default;
                return false;
            }

            int nextCharacterId = _data.NextCharacterId;
            int nextClanId = _data.NextClanId;
            int nextItemBefore = _data.NextItemObjectId;
            var release = ObjectIdSet(current(character!));
            (List<StoredItemDto> rows, int nextItemAfter) =
                CopyItemsAssigningIdsSnapshot(items, release, nextItemBefore);
            prepared = new PreparedItemContainerReplace(
                rows,
                fence,
                nextCharacterId,
                nextClanId,
                nextItemAfter,
                nextItemAfter != nextItemBefore);
            return true;
        }
    }

    bool TryMutateCharacter(string account, int characterId, AccountSessionFence fence, Action<CharacterDto> mutate)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (!CharacterWriteAllowed(character, fence))
                return false;
            mutate(character!);
            Save();
            return true;
        }
    }

    public bool TryReplaceItems(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CharacterInventory.Validate(items);
        return TryMutateCharacter(account, characterId, fence, character =>
        {
            var release = ObjectIdSet(character.Items);
            character.Items = CopyItemsAssigningIds(items, release);
        });
    }

    public bool TryReplaceWarehouse(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CharacterInventory.Validate(items);
        return TryMutateCharacter(account, characterId, fence, character =>
        {
            var release = ObjectIdSet(character.Warehouse);
            character.Warehouse = CopyItemsAssigningIds(items, release);
        });
    }

    public bool TryReplaceFreight(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CharacterInventory.Validate(items);
        return TryMutateCharacter(account, characterId, fence, character =>
        {
            var release = ObjectIdSet(character.Freight);
            character.Freight = CopyItemsAssigningIds(items, release);
        });
    }

    public bool TrySaveVitals(string account, int characterId, AccountSessionFence fence, int hp, int mp, int cp) =>
        TryMutateCharacter(account, characterId, fence, character =>
        {
            character.Hp = hp;
            character.Mp = mp;
            character.Cp = cp;
        });

    public bool TrySaveProgress(
        string account,
        int characterId,
        AccountSessionFence fence,
        int level,
        long exp,
        int sp,
        int maxHp,
        int hp,
        int maxMp,
        int mp,
        int maxCp,
        int cp)
    {
        if (level < 1 || exp < 0 || sp < 0 || maxHp < 0 || hp < 0 || maxMp < 0 || mp < 0 || maxCp < 0 || cp < 0)
            return false;
        return TryMutateCharacter(account, characterId, fence, character =>
        {
            character.Level = level;
            character.Exp = exp;
            character.Sp = sp;
            character.MaxHp = maxHp;
            character.Hp = hp;
            character.MaxMp = maxMp;
            character.Mp = mp;
            character.MaxCp = maxCp;
            character.Cp = cp;
        });
    }

    public bool TrySaveClass(string account, int characterId, AccountSessionFence fence, int classId)
    {
        if (classId < 0)
            return false;
        return TryMutateCharacter(account, characterId, fence, character => character.ClassId = classId);
    }

    public bool TrySaveClassState(string account, int characterId, AccountSessionFence fence, CharacterClassState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return TryMutateCharacter(account, characterId, fence, character => character.ClassState = state.Clone());
    }

    public bool TrySaveHenna(string account, int characterId, AccountSessionFence fence, int dye1, int dye2, int dye3) =>
        TryMutateCharacter(account, characterId, fence, character =>
        {
            character.HennaDye1 = Math.Max(0, dye1);
            character.HennaDye2 = Math.Max(0, dye2);
            character.HennaDye3 = Math.Max(0, dye3);
        });

    public bool TrySaveDeathPenalty(string account, int characterId, AccountSessionFence fence, int level)
    {
        if (level < 0)
            return false;
        return TryMutateCharacter(account, characterId, fence, character => character.DeathPenaltyLevel = level);
    }

    public bool TrySaveKarmaPk(string account, int characterId, AccountSessionFence fence, int karma, int pkKills, int pvpKills)
    {
        if (karma < 0 || pkKills < 0 || pvpKills < 0)
            return false;
        return TryMutateCharacter(account, characterId, fence, character =>
        {
            character.Karma = karma;
            character.PkKills = pkKills;
            character.PvpKills = pvpKills;
        });
    }

    public bool TrySaveNewbieRewardMask(string account, int characterId, AccountSessionFence fence, int mask)
    {
        if (mask < 0)
            return false;
        return TryMutateCharacter(account, characterId, fence, character => character.NewbieRewardMask = mask);
    }

    public bool TryReplaceQuests(string account, int characterId, AccountSessionFence fence, IReadOnlyList<QuestSaveRow> quests)
    {
        ArgumentNullException.ThrowIfNull(quests);
        if (!ValidQuests(quests))
            return false;
        return TryMutateCharacter(account, characterId, fence, character =>
            character.Quests = quests.Select(CopyQuest).ToList());
    }

    public bool TryReplaceLearnedSkills(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSkill> skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        var ids = new HashSet<int>();
        foreach (var s in skills)
        {
            if (s == null || !s.IsValid || !ids.Add(s.SkillId))
                return false;
        }

        return TryMutateCharacter(account, characterId, fence, character =>
            character.LearnedSkills = skills.OrderBy(s => s.SkillId)
                .Select(s => new StoredSkillDto { SkillId = s.SkillId, Level = s.Level }).ToList());
    }

    public bool TryReplaceEffects(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredEffect> effects)
    {
        ArgumentNullException.ThrowIfNull(effects);
        var ids = new HashSet<int>();
        foreach (var e in effects)
        {
            if (e == null || !e.IsValid || !ids.Add(e.SkillId))
                return false;
        }

        return TryMutateCharacter(account, characterId, fence, character =>
            character.Effects = effects.OrderBy(e => e.SkillId)
                .Select(e => new StoredEffectDto
                {
                    SkillId = e.SkillId,
                    Level = e.Level,
                    RemainingSeconds = e.RemainingSeconds,
                    ReuseDelayMs = e.ReuseDelayMs,
                    SystimeMs = e.SystimeMs,
                    RestoreType = e.RestoreType,
                    MdotTicksRemaining = e.MdotTicksRemaining,
                    MdotNextTickAtUnixMs = e.MdotNextTickAtUnixMs
                }).ToList());
    }

    public bool TryReplaceKnownRecipes(string account, int characterId, AccountSessionFence fence, IReadOnlyList<int> recipeIds)
    {
        ArgumentNullException.ThrowIfNull(recipeIds);
        var seen = new HashSet<int>();
        foreach (int id in recipeIds)
        {
            if (id < 1 || !seen.Add(id))
                return false;
        }

        return TryMutateCharacter(account, characterId, fence, character =>
            character.KnownRecipes = recipeIds.OrderBy(id => id).ToList());
    }

    public bool TryReplaceFriends(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSocial> friends)
    {
        ArgumentNullException.ThrowIfNull(friends);
        if (!ValidateSocialList(friends))
            return false;
        return TryMutateCharacter(account, characterId, fence, character =>
            character.Friends = friends
                .OrderBy(f => f.ObjectId)
                .Select(f => new StoredSocialDto { ObjectId = f.ObjectId, Name = f.Name.Trim() })
                .ToList());
    }

    public bool TryReplaceBlocked(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredSocial> blocked, bool blockAll)
    {
        ArgumentNullException.ThrowIfNull(blocked);
        if (!ValidateSocialList(blocked))
            return false;
        return TryMutateCharacter(account, characterId, fence, character =>
        {
            character.Blocked = blocked
                .OrderBy(f => f.ObjectId)
                .Select(f => new StoredSocialDto { ObjectId = f.ObjectId, Name = f.Name.Trim() })
                .ToList();
            character.BlockAll = blockAll;
        });
    }

    public bool TryReplaceShortcuts(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredShortcut> shortcuts)
    {
        ArgumentNullException.ThrowIfNull(shortcuts);
        var slots = new HashSet<int>();
        foreach (var s in shortcuts)
        {
            if (s == null || !s.IsValid || !slots.Add(s.WorldSlot))
                return false;
        }

        return TryMutateCharacter(account, characterId, fence, character =>
            character.Shortcuts = shortcuts.OrderBy(s => s.WorldSlot).Select(CopyShortcut).ToList());
    }

    public bool TryReplaceAutoShots(string account, int characterId, AccountSessionFence fence, IReadOnlyList<int> itemIds)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        var seen = new HashSet<int>();
        foreach (int id in itemIds)
        {
            if (id < 1 || !seen.Add(id))
                return false;
        }

        return TryMutateCharacter(account, characterId, fence, character =>
            character.AutoShotItemIds = itemIds.OrderBy(id => id).ToList());
    }

    public bool TryReplaceMacros(string account, int characterId, AccountSessionFence fence, IReadOnlyList<StoredMacro> macros)
    {
        ArgumentNullException.ThrowIfNull(macros);
        var ids = new HashSet<int>();
        foreach (var m in macros)
        {
            if (m == null || m.Id <= 0 || string.IsNullOrEmpty(m.Name) || !ids.Add(m.Id))
                return false;
            if (m.Commands == null || m.Commands.Count > StoredMacro.MaxCommands)
                return false;
        }

        return TryMutateCharacter(account, characterId, fence, character =>
            character.Macros = macros.OrderBy(m => m.Id).Select(CopyMacroDto).ToList());
    }
}
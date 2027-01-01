using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Quests;

namespace Fineage.Zone.World;

/// <summary>
/// Write facade over <see cref="IAccountStore"/>. Currency, items, warehouse and freight stay on the caller and
/// commit with the economy ledger before the client is told success. Every other character write is an immutable
/// snapshot handed to <see cref="CharacterPersistWorker"/> once that worker is running (the hosted simulation).
/// Hand-driven worlds (tests, hooks before <c>StartSimulation</c>) still write inline, because there is no worker.
/// </summary>
sealed class ZoneCharacterPersist
{
    const string Character = CharacterPersistWorker.CharacterDomain;
    const string Pet = CharacterPersistWorker.PetDomain;

    readonly IAccountStore? _accounts;
    readonly CharacterPersistWorker _worker;

    public ZoneCharacterPersist(IAccountStore? accounts, CharacterPersistWorker worker)
    {
        _accounts = accounts;
        _worker = worker;
    }

    public bool Enabled => _accounts != null;

    /// <summary>
    /// Economic commit (caller thread) or a versioned snapshot. <paramref name="apply"/> for a snapshot must close
    /// only over copies, never over live entity fields.
    /// </summary>
    bool Write(
        string kind,
        string domain,
        int ownerId,
        string account,
        bool economic,
        AccountSessionFence fence,
        Func<IAccountStore, AccountSessionFence, bool> apply)
    {
        if (_accounts == null)
            return true;
        if (economic || !_worker.IsRunning)
            return apply(_accounts, fence);
        _worker.Enqueue(domain, ownerId, kind, account, fence, apply);
        return true;
    }

    static void RequireSessionFence(ZoneSession session, string operation)
    {
        // Invalid fence: offline/admin path, or a superseded session's final evict flush (see PersistUnlinkSnapshot).
        if (!session.SessionFence.IsValid)
            return;
        session.SessionFence.RequireValid(operation);
    }

    static T[] Copy<T>(IReadOnlyList<T> rows)
    {
        var copy = new T[rows.Count];
        for (int i = 0; i < rows.Count; i++)
            copy[i] = rows[i];
        return copy;
    }

    static QuestSaveRow[] CopyQuests(IReadOnlyList<QuestSaveRow> quests)
    {
        var copy = new QuestSaveRow[quests.Count];
        for (int i = 0; i < quests.Count; i++)
        {
            var row = quests[i];
            copy[i] = row with { Vars = Copy(row.Vars) };
        }

        return copy;
    }

    public void SavePresence(ZoneSession session, int x, int y, int z, DateTimeOffset? lastAccess)
    {
        RequireSessionFence(session, nameof(SavePresence));
        Write(nameof(SavePresence), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySavePresence(session.Account, session.ObjectId, fence, x, y, z, lastAccess));
    }

    public void SaveVitals(ZoneSession session, int hp, int mp, int cp)
    {
        RequireSessionFence(session, nameof(SaveVitals));
        Write(nameof(SaveVitals), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySaveVitals(session.Account, session.ObjectId, fence, hp, mp, cp));
    }

    public void SaveProgress(
        ZoneSession session,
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
        RequireSessionFence(session, nameof(SaveProgress));
        Write(nameof(SaveProgress), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySaveProgress(session.Account, session.ObjectId, fence, level, exp, sp, maxHp, hp, maxMp, mp, maxCp, cp));
    }

    public StoredPet? FindPet(int controlObjectId) => _accounts?.FindPet(controlObjectId);

    public void SavePet(StoredPet pet)
    {
        // Bag rows commit with the economy ledger; vitals-only snapshots must not clobber items (#1574).
        var snapshot = pet with { Items = [] };
        Write(nameof(SavePet), Pet, snapshot.ControlObjectId, "", economic: false, default,
            (store, _) => store.SavePet(snapshot));
    }

    public void DeletePet(int controlObjectId) =>
        Write(nameof(DeletePet), Pet, controlObjectId, "", economic: false, default,
            (store, _) => store.DeletePet(controlObjectId));

    public bool PetNameExists(string name, int npcId, int exceptControlObjectId) =>
        _accounts?.PetNameExists(name, npcId, exceptControlObjectId) ?? false;

    public void SaveClass(ZoneSession session, int classId)
    {
        RequireSessionFence(session, nameof(SaveClass));
        Write(nameof(SaveClass), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySaveClass(session.Account, session.ObjectId, fence, classId));
    }

    public void SaveNewbieRewardMask(ZoneSession session, int mask)
    {
        RequireSessionFence(session, nameof(SaveNewbieRewardMask));
        Write(nameof(SaveNewbieRewardMask), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySaveNewbieRewardMask(session.Account, session.ObjectId, fence, mask));
    }

    public void SaveClassState(ZoneSession session, CharacterClassState state)
    {
        RequireSessionFence(session, nameof(SaveClassState));
        var snapshot = state.Clone();
        Write(nameof(SaveClassState), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySaveClassState(session.Account, session.ObjectId, fence, snapshot));
    }

    public void SaveDeathPenalty(ZoneSession session, int level)
    {
        RequireSessionFence(session, nameof(SaveDeathPenalty));
        Write(nameof(SaveDeathPenalty), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySaveDeathPenalty(session.Account, session.ObjectId, fence, level));
    }

    public void SaveHenna(ZoneSession session, int dye1, int dye2, int dye3)
    {
        RequireSessionFence(session, nameof(SaveHenna));
        Write(nameof(SaveHenna), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySaveHenna(session.Account, session.ObjectId, fence, dye1, dye2, dye3));
    }

    public void SaveKarmaPk(ZoneSession session, int karma, int pkKills, int pvpKills)
    {
        RequireSessionFence(session, nameof(SaveKarmaPk));
        Write(nameof(SaveKarmaPk), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TrySaveKarmaPk(session.Account, session.ObjectId, fence, karma, pkKills, pvpKills));
    }

    public bool ReplaceItems(ZoneSession session, IReadOnlyList<StoredItem> items)
    {
        RequireSessionFence(session, nameof(ReplaceItems));
        return Write(nameof(ReplaceItems), Character, session.ObjectId, session.Account, economic: true, session.SessionFence,
            (store, fence) => store.TryReplaceItems(session.Account, session.ObjectId, fence, items));
    }

    public bool ReplaceWarehouse(ZoneSession session, IReadOnlyList<StoredItem> items)
    {
        RequireSessionFence(session, nameof(ReplaceWarehouse));
        return Write(nameof(ReplaceWarehouse), Character, session.ObjectId, session.Account, economic: true, session.SessionFence,
            (store, fence) => store.TryReplaceWarehouse(session.Account, session.ObjectId, fence, items));
    }

    public bool ReplaceFreight(ZoneSession session, IReadOnlyList<StoredItem> items)
    {
        RequireSessionFence(session, nameof(ReplaceFreight));
        return Write(nameof(ReplaceFreight), Character, session.ObjectId, session.Account, economic: true, session.SessionFence,
            (store, fence) => store.TryReplaceFreight(session.Account, session.ObjectId, fence, items));
    }

    public void ReplaceQuests(ZoneSession session, IReadOnlyList<QuestSaveRow> quests)
    {
        RequireSessionFence(session, nameof(ReplaceQuests));
        var copy = CopyQuests(quests);
        Write(nameof(ReplaceQuests), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TryReplaceQuests(session.Account, session.ObjectId, fence, copy));
    }

    public void ReplaceLearnedSkills(ZoneSession session, IReadOnlyList<StoredSkill> skills)
    {
        RequireSessionFence(session, nameof(ReplaceLearnedSkills));
        var copy = Copy(skills);
        Write(nameof(ReplaceLearnedSkills), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TryReplaceLearnedSkills(session.Account, session.ObjectId, fence, copy));
    }

    public void ReplaceKnownRecipes(ZoneSession session, IReadOnlyList<int> recipeIds)
    {
        RequireSessionFence(session, nameof(ReplaceKnownRecipes));
        var copy = Copy(recipeIds);
        Write(nameof(ReplaceKnownRecipes), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, fence) => store.TryReplaceKnownRecipes(session.Account, session.ObjectId, fence, copy));
    }

    public void ReplaceFriends(string account, int characterId, IReadOnlyList<StoredSocial> friends)
    {
        var copy = Copy(friends);
        Write(nameof(ReplaceFriends), Character, characterId, account, economic: false, default,
            (store, fence) => store.TryReplaceFriends(account, characterId, fence, copy));
    }

    public void ReplaceFriends(ZoneSession session, IReadOnlyList<StoredSocial> friends) =>
        ReplaceFriends(session, session.SessionFence, friends);

    public void ReplaceFriends(ZoneSession session, AccountSessionFence fence, IReadOnlyList<StoredSocial> friends)
    {
        var copy = Copy(friends);
        Write(nameof(ReplaceFriends), Character, session.ObjectId, session.Account, economic: false, fence,
            (store, resolved) => store.TryReplaceFriends(session.Account, session.ObjectId, resolved, copy));
    }

    public void ReplaceBlocked(ZoneSession session, IReadOnlyList<StoredSocial> blocked, bool blockAll)
    {
        RequireSessionFence(session, nameof(ReplaceBlocked));
        var copy = Copy(blocked);
        Write(nameof(ReplaceBlocked), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, resolved) => store.TryReplaceBlocked(session.Account, session.ObjectId, resolved, copy, blockAll));
    }

    public bool ReplaceShortcuts(ZoneSession session, IReadOnlyList<StoredShortcut> shortcuts)
    {
        RequireSessionFence(session, nameof(ReplaceShortcuts));
        var copy = Copy(shortcuts);
        return Write(nameof(ReplaceShortcuts), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, resolved) => store.TryReplaceShortcuts(session.Account, session.ObjectId, resolved, copy));
    }

    public bool ReplaceAutoShots(ZoneSession session, IReadOnlyList<int> itemIds)
    {
        RequireSessionFence(session, nameof(ReplaceAutoShots));
        var copy = Copy(itemIds);
        return Write(nameof(ReplaceAutoShots), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, resolved) => store.TryReplaceAutoShots(session.Account, session.ObjectId, resolved, copy));
    }

    public bool ReplaceMacros(ZoneSession session, IReadOnlyList<StoredMacro> macros)
    {
        RequireSessionFence(session, nameof(ReplaceMacros));
        var copy = Copy(macros);
        return Write(nameof(ReplaceMacros), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, resolved) => store.TryReplaceMacros(session.Account, session.ObjectId, resolved, copy));
    }

    public void ReplaceEffects(ZoneSession session, IReadOnlyList<StoredEffect> effects)
    {
        RequireSessionFence(session, nameof(ReplaceEffects));
        var copy = Copy(effects);
        Write(nameof(ReplaceEffects), Character, session.ObjectId, session.Account, economic: false, session.SessionFence,
            (store, resolved) => store.TryReplaceEffects(session.Account, session.ObjectId, resolved, copy));
    }

    public bool ReplaceItemsFromInventory(ZoneSession session, PlayerInventory inventory) =>
        ReplaceItems(session, CharacterInventory.Rows(inventory));

    public void SaveQuestProgress(ZoneSession session, ZoneEntity entity)
    {
        if (_accounts == null)
            return;
        ReplaceQuests(session, entity.Quests.Save());
        SaveProgress(
            session,
            entity.Level,
            entity.Exp,
            entity.Sp,
            entity.MaxHp,
            entity.CurHp,
            entity.MaxMp,
            entity.CurMp,
            entity.MaxCp,
            entity.CurCp);
    }
}
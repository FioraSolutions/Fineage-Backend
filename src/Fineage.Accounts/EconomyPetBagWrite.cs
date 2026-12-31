namespace Fineage.Accounts;

/// <summary>
/// Pet bag (and optional row delete) in an <see cref="IAccountStore.CommitEconomy"/> call. Day-to-day vitals stay on
/// <see cref="IAccountStore.SavePet"/> (update-only). Row create/delete/bag-only replace use <see cref="UpsertRow"/> and
/// <see cref="DeletePetRow"/>; evolution and other npc/level changes set <see cref="ReplaceFullPetRow"/>.
/// </summary>
public sealed class EconomyPetBagWrite
{
    public EconomyPetBagWrite(string account, int ownerCharacterId, int controlObjectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        if (ownerCharacterId <= 0)
            throw new ArgumentOutOfRangeException(nameof(ownerCharacterId));
        if (controlObjectId <= 0)
            throw new ArgumentOutOfRangeException(nameof(controlObjectId));
        Account = account;
        OwnerCharacterId = ownerCharacterId;
        ControlObjectId = controlObjectId;
    }

    public string Account { get; }

    public int OwnerCharacterId { get; }

    public int ControlObjectId { get; }

    /// <summary>When set, replaces the pet bag JSON for this control object id.</summary>
    public IReadOnlyList<StoredItem>? Items { get; set; }

    /// <summary>Full pet row (vitals + bag). Required for bag commits except <see cref="DeletePetRow"/>.</summary>
    public StoredPet? UpsertRow { get; set; }

    /// <summary>When true, deletes the pet row in the same transaction (decayed pet / destroyed collar).</summary>
    public bool DeletePetRow { get; set; }

    /// <summary>
    /// When true, <see cref="UpsertRow"/> replaces the full pets row (npc_id, level, vitals, bag). Default economy
    /// upsert on an existing row updates only owner + items (vitals stay on <see cref="IAccountStore.SavePet"/>).
    /// </summary>
    public bool ReplaceFullPetRow { get; set; }

    /// <summary>Set by the store when this commit inserted a new pets row (not a bag-only touch).</summary>
    public bool EconomyInsertedNewRow { get; set; }

    public AccountSessionFence SessionFence { get; set; }
}
namespace Fineage.Accounts;

/// <summary>
/// Pet bag (and optional row delete) in an <see cref="IAccountStore.CommitEconomy"/> call. Vitals stay on
/// <see cref="IAccountStore.SavePet"/> updates vitals on existing rows only. Row create/delete/replace uses
/// <see cref="UpsertRow"/> and <see cref="DeletePetRow"/> in this path.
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

    public AccountSessionFence SessionFence { get; set; }
}
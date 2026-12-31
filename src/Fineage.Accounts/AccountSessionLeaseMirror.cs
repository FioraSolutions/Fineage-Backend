namespace Fineage.Accounts;

/// <summary>Shared enter-path mirror gate (#1586 Batch 44): memory never blocks a newer ticket when the mirror lags.</summary>
public static class AccountSessionLeaseMirror
{
    /// <summary>
    /// Refuse before Postgres only when the in-process mirror already shows a strictly higher fencing generation for
    /// this character.
    /// </summary>
    public static bool ShouldRefuseEnterFromMirror(IAccountStore store, string account, int characterId, AccountSessionFence incoming)
    {
        if (!incoming.IsValid)
            return false;
        return store.TryGetActiveSessionFence(account, characterId, out AccountSessionFence mirror)
            && mirror.IsValid
            && mirror.Generation > incoming.Generation;
    }

    /// <summary>
    /// Applies a DB-confirmed fence to the in-memory mirror without downgrading a strictly higher generation (#1586 Batch 47).
    /// </summary>
    public static bool TryApplyDurableConfirmation(
        MemoryAccountStore inner,
        string account,
        int characterId,
        AccountSessionFence confirmed,
        long heartbeatMs,
        string? zoneId = null) =>
        inner.TryApplyDurableSessionLeaseMirror(account, characterId, confirmed, heartbeatMs, zoneId);
}
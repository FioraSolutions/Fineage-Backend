using Fineage.Accounts;
using Xunit;

namespace Fineage.Testing;

public static class AccountSessionLeaseTestKit
{
    public static AccountSessionFence AcquireLease(
        IAccountStore store,
        string account,
        int characterId,
        string? zoneId = null,
        AccountSessionLeaseCaptureMode mode = AccountSessionLeaseCaptureMode.HandoffTicket)
    {
        string zone = zoneId ?? ZoneIdentity.Resolve();
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                account,
                characterId,
                zone,
                Guid.NewGuid(),
                mode,
                out AccountSessionFence fence));
        return fence;
    }

    public static bool SavePresence(
        IAccountStore store,
        string account,
        int characterId,
        int x,
        int y,
        int z,
        DateTimeOffset? lastAccess = null,
        string? zoneId = null) =>
        store.TrySavePresence(account, characterId, AcquireLease(store, account, characterId, zoneId), x, y, z, lastAccess);
}
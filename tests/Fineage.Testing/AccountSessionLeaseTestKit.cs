using Fineage.Accounts;
using Xunit;

namespace Fineage.Testing;

public static class AccountSessionLeaseTestKit
{
    public static AccountSessionFence AcquireLease(
        IAccountStore store,
        string account,
        int characterId,
        string zoneId = "zone-1",
        AccountSessionLeaseCaptureMode mode = AccountSessionLeaseCaptureMode.HandoffTicket)
    {
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                account,
                characterId,
                zoneId,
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
        string zoneId = "zone-1") =>
        store.TrySavePresence(account, characterId, AcquireLease(store, account, characterId, zoneId), x, y, z, lastAccess);
}
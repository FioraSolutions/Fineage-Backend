using Fineage.Accounts;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class AccountSessionFenceForPersistTests
{
    static void SeedAccount(MemoryAccountStore store, string account, out CharacterRecord created)
    {
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(account, "Char", 0, 0, 0, out var character));
        created = character!;
    }

    [Fact]
    public void Stale_captured_fence_with_active_lease_is_superseded_not_upgraded()
    {
        var store = MemoryAccountStore.InMemory();
        SeedAccount(store, "acct", out var created);
        var firstSession = Guid.NewGuid();
        var oldFence = new AccountSessionFence(firstSession, 1);
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease("acct", created.Id, "zone-a", firstSession, AccountSessionLeaseCaptureMode.HandoffTicket, out oldFence));

        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                "acct",
                created.Id,
                "zone-a",
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));

        var outcome = AccountSessionFenceForPersist.ResolveEconomyOwnerBag(
            store, "acct", created.Id, oldFence, logoutOfflineWhenStale: false);

        Assert.Equal(AccountSessionFencePersistStatus.Superseded, outcome.Status);
        Assert.False(outcome.Fence.IsValid);
    }

    [Fact]
    public void Refreshed_captured_fence_is_ready()
    {
        var store = MemoryAccountStore.InMemory();
        SeedAccount(store, "acct", out var created);
        var fence = new AccountSessionFence(Guid.NewGuid(), 1);
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease("acct", created!.Id, "zone-a", fence.SessionId, AccountSessionLeaseCaptureMode.HandoffTicket, out _));

        var outcome = AccountSessionFenceForPersist.ResolveEconomyOwnerBag(
            store, "acct", created.Id, fence, logoutOfflineWhenStale: false);

        Assert.Equal(AccountSessionFencePersistStatus.Ready, outcome.Status);
        Assert.Equal(fence, outcome.Fence);
    }

    [Fact]
    public void Character_snapshot_with_active_lease_is_superseded_even_when_allow_offline()
    {
        var store = MemoryAccountStore.InMemory();
        SeedAccount(store, "acct", out var created);
        var firstSession = Guid.NewGuid();
        var oldFence = new AccountSessionFence(firstSession, 1);
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease("acct", created.Id, "zone-a", firstSession, AccountSessionLeaseCaptureMode.HandoffTicket, out oldFence));

        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                "acct",
                created.Id,
                "zone-a",
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));

        var outcome = AccountSessionFenceForPersist.ResolveCharacterSnapshot(
            store, "acct", created.Id, oldFence, allowOfflineWhenStale: true);

        Assert.Equal(AccountSessionFencePersistStatus.Superseded, outcome.Status);
    }

    [Fact]
    public void Stale_captured_fence_with_active_lease_commits_offline_when_logout_save_still_in_flight()
    {
        var store = MemoryAccountStore.InMemory();
        SeedAccount(store, "acct", out var created);
        var firstSession = Guid.NewGuid();
        var oldFence = new AccountSessionFence(firstSession, 1);
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease("acct", created.Id, "zone-a", firstSession, AccountSessionLeaseCaptureMode.HandoffTicket, out oldFence));

        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                "acct",
                created.Id,
                "zone-a",
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));

        var outcome = AccountSessionFenceForPersist.ResolveEconomyOwnerBag(
            store, "acct", created.Id, oldFence, logoutOfflineWhenStale: true);

        Assert.Equal(AccountSessionFencePersistStatus.Offline, outcome.Status);
        Assert.False(outcome.Fence.IsValid);
    }

    [Fact]
    public void Logout_offline_path_allows_invalid_captured_fence()
    {
        var store = MemoryAccountStore.InMemory();
        SeedAccount(store, "acct", out var created);

        var outcome = AccountSessionFenceForPersist.ResolveEconomyOwnerBag(
            store, "acct", created!.Id, default, logoutOfflineWhenStale: true);

        Assert.Equal(AccountSessionFencePersistStatus.Offline, outcome.Status);
    }
}
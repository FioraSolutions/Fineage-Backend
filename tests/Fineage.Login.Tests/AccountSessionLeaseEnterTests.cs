using Fineage.Accounts;
using Fineage.Testing;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class AccountSessionLeaseEnterTests
{
    [Fact]
    public void Enter_confirm_requires_database_even_when_mirror_matches()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("hero", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("hero", "Hero", 0, 0, 0, out var created));
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, "hero", created!.Id);

        var result = store.TryConfirmAccountSessionLeaseAtEnter("hero", created.Id, fence);
        Assert.Equal(AccountSessionLeaseEnterStatus.Confirmed, result.Status);
        Assert.True(store.IsCharacterInSession(created.Id));
    }

    [Fact]
    public void Enter_confirm_mirror_refuses_obvious_in_process_mismatch()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("hero", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("hero", "Hero", 0, 0, 0, out var created));
        AccountSessionFence held = AccountSessionLeaseTestKit.AcquireLease(store, "hero", created!.Id);
        var stale = new AccountSessionFence(Guid.NewGuid(), held.Generation);

        var result = store.TryConfirmAccountSessionLeaseAtEnter("hero", created.Id, stale);
        Assert.Equal(AccountSessionLeaseEnterStatus.MirrorRefused, result.Status);
    }

    [Fact]
    public void Batch_refresh_online_reports_stolen_character_ids()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("hero", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("hero", "Hero", 0, 0, 0, out var created));
        int id = created!.Id;
        AccountSessionFence oldFence = AccountSessionLeaseTestKit.AcquireLease(store, "hero", id);
        AccountSessionFence newFence = AccountSessionLeaseTestKit.AcquireLease(store, "hero", id);

        IReadOnlyList<int> refused = store.RefreshAccountSessionLeasesOnline(
        [
            new AccountSessionLeaseOnlineSession("hero", id, oldFence),
        ]);
        Assert.Contains(id, refused);
        Assert.True(store.TryGetActiveSessionFence("hero", id, out AccountSessionFence active));
        Assert.Equal(newFence, active);
    }

    [Fact]
    public void Release_only_matches_exact_session_and_generation()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("hero", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("hero", "Hero", 0, 0, 0, out var created));
        int id = created!.Id;
        AccountSessionFence first = AccountSessionLeaseTestKit.AcquireLease(store, "hero", id);
        AccountSessionFence second = AccountSessionLeaseTestKit.AcquireLease(store, "hero", id);

        Assert.False(store.TryReleaseAccountSessionLease("hero", id, first));
        Assert.True(store.TryGetActiveSessionFence("hero", id, out AccountSessionFence active));
        Assert.Equal(second, active);

        Assert.True(store.TryReleaseAccountSessionLease("hero", id, second));
        Assert.False(store.TryGetActiveSessionFence("hero", id, out _));
    }
}
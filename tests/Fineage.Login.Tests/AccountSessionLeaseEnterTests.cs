using System.Reflection;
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
    public void Enter_mirror_refuses_only_when_memory_generation_is_strictly_higher()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("hero", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("hero", "Hero", 0, 0, 0, out var created));
        AccountSessionFence first = AccountSessionLeaseTestKit.AcquireLease(store, "hero", created!.Id);
        _ = AccountSessionLeaseTestKit.AcquireLease(store, "hero", created.Id);

        var mirrorRefused = store.TryConfirmAccountSessionLeaseAtEnter("hero", created.Id, first);
        Assert.Equal(AccountSessionLeaseEnterStatus.MirrorRefused, mirrorRefused.Status);

        AccountSessionFence current = AccountSessionLeaseTestKit.AcquireLease(store, "hero", created.Id);
        var wrongSessionSameGeneration = new AccountSessionFence(Guid.NewGuid(), current.Generation);
        var dbRefused = store.TryConfirmAccountSessionLeaseAtEnter("hero", created.Id, wrongSessionSameGeneration);
        Assert.Equal(AccountSessionLeaseEnterStatus.DatabaseRefused, dbRefused.Status);
    }

    [Fact]
    public void New_login_ticket_succeeds_when_memory_mirror_lags_database()
    {
        var inner = MemoryAccountStore.InMemory();
        var lagging = LaggingMirrorStore.Wrap(inner);
        Assert.Equal(AddAccountStatus.Created, inner.TryAddAccount("hero", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, inner.TryAddCharacter("hero", "Hero", 0, 0, 0, out var created));
        AccountSessionFence oldFence = AccountSessionLeaseTestKit.AcquireLease(inner, "hero", created!.Id);
        lagging.StaleMirror = oldFence;
        AccountSessionFence newFence = AccountSessionLeaseTestKit.AcquireLease(inner, "hero", created.Id);

        var result = lagging.Proxy.TryConfirmAccountSessionLeaseAtEnter("hero", created.Id, newFence);
        Assert.Equal(AccountSessionLeaseEnterStatus.Confirmed, result.Status);
    }

    [Fact]
    public void Batch_refresh_online_reports_sessions_missing_from_durable_returning()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("hero", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("hero", "Hero", 0, 0, 0, out var created));
        int id = created!.Id;
        AccountSessionFence oldFence = AccountSessionLeaseTestKit.AcquireLease(store, "hero", id);
        AccountSessionLeaseTestKit.AcquireLease(store, "hero", id);

        IReadOnlyList<AccountSessionLeaseOnlineSession> refused = store.RefreshAccountSessionLeasesOnline(
        [
            new AccountSessionLeaseOnlineSession("hero", id, oldFence),
        ]);
        Assert.Single(refused);
        Assert.Equal(oldFence, refused[0].Fence);
        Assert.True(store.TryGetActiveSessionFence("hero", id, out AccountSessionFence active));
        Assert.NotEqual(oldFence.Generation, active.Generation);
    }

    [Fact]
    public void Durable_mirror_apply_never_downgrades_strictly_higher_generation()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("hero", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter("hero", "Hero", 0, 0, 0, out var created));
        AccountSessionFence higher = AccountSessionLeaseTestKit.AcquireLease(store, "hero", created!.Id);
        _ = AccountSessionLeaseTestKit.AcquireLease(store, "hero", created.Id);
        AccountSessionFence stale = new(higher.SessionId, higher.Generation);

        Assert.True(
            AccountSessionLeaseMirror.TryApplyDurableConfirmation(store, "hero", created.Id, stale, store.Clock().ToUnixTimeMilliseconds()));
        Assert.True(store.TryGetActiveSessionFence("hero", created.Id, out AccountSessionFence mirror));
        Assert.True(mirror.Generation > stale.Generation);
    }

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

    class LaggingMirrorStore : DispatchProxy
    {
        public MemoryAccountStore Inner = null!;
        public AccountSessionFence StaleMirror;
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static LaggingMirrorStore Wrap(MemoryAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, LaggingMirrorStore>()!;
            var self = (LaggingMirrorStore)(object)proxy;
            self.Inner = inner;
            return self;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAccountStore.TryGetActiveSessionFence)
                && StaleMirror.IsValid
                && args is { Length: 3 })
            {
                args[2] = StaleMirror;
                return true;
            }

            return targetMethod.Invoke(Inner, args);
        }
    }
}
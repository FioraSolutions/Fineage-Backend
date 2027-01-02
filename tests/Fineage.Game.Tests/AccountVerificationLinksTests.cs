using Fineage.Accounts;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AccountVerificationLinksTests
{
    [Fact]
    public void Lists_accounts_sharing_telegram_or_phone_hash()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("seed", "hash", "salt", 1, null));
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("twin", "hash2", "salt2", 1, null));
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("other", "hash3", "salt3", 1, null));
        byte[] phone = [9, 9, 9];
        Assert.True(store.TrySetAccountVerification("seed", 100, phone, [1], DateTimeOffset.UtcNow, false));
        Assert.True(store.TrySetAccountVerification("twin", 100, phone, [2], DateTimeOffset.UtcNow, false));
        Assert.True(store.TrySetAccountVerification("other", 200, [8], [3], DateTimeOffset.UtcNow, false));

        IReadOnlyList<string> linked = store.ListAccountsLinkedByVerification("seed");
        Assert.Contains("seed", linked);
        Assert.Contains("twin", linked);
        Assert.DoesNotContain("other", linked);
    }
}
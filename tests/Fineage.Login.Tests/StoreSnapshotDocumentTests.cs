using Fineage.Accounts;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class StoreSnapshotDocumentTests
{
    [Fact]
    public void ContainsCredentialSecrets_detects_legacy_hashes()
    {
        const string json = """{"version":1,"accounts":[{"name":"a","passwordHash":"x"}]}""";
        Assert.True(StoreSnapshotDocument.ContainsCredentialSecrets(json));
        Assert.False(StoreSnapshotDocument.ContainsCredentialSecrets(StoreSnapshotDocument.ScrubCredentialSecrets(json)));
    }
}
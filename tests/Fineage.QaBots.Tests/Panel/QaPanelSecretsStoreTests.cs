using Fineage.QaBots.Panel;
using Xunit;

namespace Fineage.QaBots.Tests.Panel;

public sealed class QaPanelSecretsStoreTests
{
    [Fact]
    public void Writes_api_key_with_posix_0600_and_masks_on_read()
    {
        if (OperatingSystem.IsWindows())
            return;

        string dir = Path.Combine(Path.GetTempPath(), "qa-panel-secrets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "secrets.json");
        var store = new QaPanelSecretsStore(path);
        const string key = "sk-test-key-abcdefghijklmnop";
        store.WriteApiKey(key);

        var mode = File.GetUnixFileMode(path);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);

        QaPanelSecretsSnapshot snap = store.Read();
        Assert.True(snap.ApiKeyConfigured);
        Assert.Equal(QaPanelSecretsStore.MaskApiKey(key), snap.ApiKeyHint);
        Assert.DoesNotContain("abcdefghijklmnop", snap.ApiKeyHint!, StringComparison.Ordinal);
        Assert.Empty(snap.Bots);

        Assert.Equal(key, store.ReadApiKey());
        store.ClearApiKey();
        Assert.False(store.Read().ApiKeyConfigured);
    }
}
using Fineage.Zone;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZonePlayerSpawnSettingsTests
{
    [Fact]
    public void Parse_spawn_protection_empty_defaults_to_zero()
    {
        Assert.Equal(0, ZonePlayerSpawnSettings.ParseSpawnProtectionSeconds(null));
        Assert.Equal(0, ZonePlayerSpawnSettings.ParseSpawnProtectionSeconds("   "));
    }

    [Fact]
    public void Parse_spawn_protection_rejects_invalid()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ZonePlayerSpawnSettings.ParseSpawnProtectionSeconds("nope"));
        Assert.Contains(ZonePlayerSpawnSettings.SpawnProtectionSecondsVariable, ex.Message);
    }
}
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AttackableAiScriptCatalogTests
{
    [Fact]
    public void LoadDefault_pins_Monastery_and_SeeThroughSilentMove_npc_lists()
    {
        var catalog = AttackableAiScriptCatalog.LoadDefault();
        Assert.True(catalog.MonasteryWeaponGateNpcIds.Contains(22124));
        Assert.True(catalog.MonasteryWeaponGateNpcIds.Contains(22129));
        Assert.True(catalog.MonasteryAggDamageReactionNpcIds.Contains(22134));
        Assert.True(catalog.SeeThroughSilentMoveNpcIds.Contains(18001));
        Assert.True(catalog.SeeThroughSilentMoveNpcIds.Contains(29013));
        Assert.True(catalog.SeeThroughSilentMove(29009));
        Assert.True(catalog.MonasteryWeaponGate(22127));
        Assert.False(catalog.MonasteryWeaponGate(22128));
    }
}
using Fineage.Game;
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class CursedWeaponItemTransferTests
{
    [Theory]
    [InlineData(8190)]
    [InlineData(8689)]
    public void Cursed_blades_are_not_tradable_dropable_or_destroyable(int itemId)
    {
        var template = GameData.LoadDefault().Items.Get(itemId);
        var item = new ItemInstance(1, template, 1);
        Assert.False(ItemTransferRules.IsTradable(item));
        Assert.False(ItemTransferRules.IsDropable(item));
        Assert.False(ItemTransferRules.IsDestroyable(item));
        Assert.False(ItemTransferRules.IsDepositable(item, privateWarehouse: true));
    }
}
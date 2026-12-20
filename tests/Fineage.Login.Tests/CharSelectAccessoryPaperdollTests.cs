using Fineage.Accounts;
using Fineage.Game;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class CharSelectAccessoryPaperdollTests
{
    const int PartyMask = 5808;
    const int CatEars = 6843;

    [Fact]
    public void PaperdollFromItems_places_mask_and_hair2_on_mobius_indexes()
    {
        var items = new[]
        {
            new StoredItem(PartyMask, 1, (int)PaperdollSlot.Hair),
            new StoredItem(CatEars, 1, (int)PaperdollSlot.Hair2),
        };
        var paperdoll = CharSelectStats.PaperdollFromItems(items);
        Assert.Equal(PartyMask, paperdoll[(int)PaperdollSlot.Hair]);
        Assert.Equal(CatEars, paperdoll[(int)PaperdollSlot.Hair2]);
        Assert.Equal(0, paperdoll[(int)PaperdollSlot.Face]);
    }
}
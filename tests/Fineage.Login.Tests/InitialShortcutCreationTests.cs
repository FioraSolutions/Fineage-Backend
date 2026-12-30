using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login.Net;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class InitialShortcutCreationTests
{
    [Theory]
    [InlineData(HumanClasses.Fighter, new[] { 0, 3, 10, 11 })]
    [InlineData(HumanClasses.Mystic, new[] { 0, 1, 3, 9, 10, 11 })]
    [InlineData(49, new[] { 0, 1, 3, 10, 11 })]
    public void Create_persists_mobius_initial_shortcuts(int classId, int[] expectedSlots)
    {
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("alice", "secretsecret1").Ok);

        var created = service.CreateHuman("alice", "C" + classId, classId, race: RaceOf(classId));
        Assert.True(created.Ok, created.Message);

        var saved = store.FindById("alice", created.Value!.Id);
        Assert.NotNull(saved?.Shortcuts);
        Assert.Equal(expectedSlots, saved.Shortcuts!.Select(s => s.Slot).OrderBy(s => s).ToArray());
    }

    [Fact]
    public void Tutorial_guide_shortcut_uses_saved_object_id_from_character()
    {
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("alice", "secretsecret1").Ok);
        var created = service.CreateHuman("alice", "Aria", HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);

        var guideItem = Assert.Single(created.Value!.Items!, i => i.ItemId == 5588);
        var shortcut = Assert.Single(created.Value.Shortcuts!, s => s.Slot == 11 && s.Type == StoredShortcut.TypeItem);
        Assert.Equal(guideItem.ObjectId, shortcut.Id);
        Assert.Equal(5588, shortcut.Level);

        var reloaded = store.FindById("alice", created.Value.Id)!;
        var guideSaved = Assert.Single(reloaded.Items!, i => i.ItemId == 5588);
        var shortcutSaved = Assert.Single(reloaded.Shortcuts!, s => s.Slot == 11);
        Assert.Equal(guideSaved.ObjectId, shortcutSaved.Id);
    }

    static int RaceOf(int classId) =>
        CharacterCreateOptions.PlaytestStarters.First(p => p.ClassId == classId).Race;
}
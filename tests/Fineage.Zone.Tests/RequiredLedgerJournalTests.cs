using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class RequiredLedgerJournalTests
{
    [Fact]
    public void World_with_accounts_requires_explicit_journal()
    {
        var store = MemoryAccountStore.InMemory();
        var error = Assert.Throws<InvalidOperationException>(() => TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, accounts: store, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate)));
        Assert.Contains("ILedgerJournal", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void World_without_accounts_still_defaults_memory_journal_for_unit_tests()
    {
        var world = TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        Assert.Equal(LedgerChain.Genesis, world.LedgerForTests.Head);
    }
}
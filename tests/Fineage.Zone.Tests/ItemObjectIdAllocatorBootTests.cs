using Fineage.Accounts;
using Fineage.Testing;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Zone.Drops;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ItemObjectIdAllocatorBootTests
{
    const int Harvester = 5125;
    const int OwnedInstance = 100_000;

    [Fact]
    public void World_without_accounts_fails_when_the_journal_already_owns_instances()
    {
        var journal = SeedJournalWithInstance(OwnedInstance);
        var error = Assert.Throws<InvalidOperationException>(() => TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, ledgerJournal: journal, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate)));
        Assert.Contains("IAccountStore.NextItemObjectId", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Non_stackable_loot_uses_an_id_above_journal_owned_instances()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("boot", "h", "s", 1, null));
        var journal = new MemoryLedgerJournal();
        // A live owner: a stored character holding the highest instance id the journal ever handed out.
        Assert.Equal(CreateCharacterStatus.Ok,
            store.TryAddCharacter("boot", "Keeper", classId: 0, race: 0, sex: 0, out var keeperRow, level: 1));
        int keeper = keeperRow.Id;
        SeedJournalWithInstance(journal, keeper, OwnedInstance);

        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            ledgerJournal: journal,
            spawnRandom: new Random(MobiusDropTestSeed.DefaultSeed),
            dropRandom: new Random(MobiusDropTestSeed.DefaultSeed)
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        Assert.True(OwnedInstance < world.NextItemObjectIdForTests);
        Assert.Equal(OwnedInstance, world.LedgerForTests.MaxInstanceId);
        Assert.Equal(LedgerAccount.Inventory(keeper), world.LedgerForTests.OwnerOf(OwnedInstance));

        // The highest id survives its owner's closure: the allocator floor never falls back to a spent id.
        var closing = new LedgerMove(world.LedgerForTests, () => new LedgerTxId(2, 0), LedgerTxKind.OwnerDeleted, 0, keeper, 2);
        var bag = LedgerAccount.Inventory(keeper);
        closing.Observe(bag, world.LedgerForTests.HoldingsOf(bag));
        closing.Post(bag, Harvester, -1, [OwnedInstance]);
        closing.Post(LedgerAccount.Of(SystemAccount.Destroyed), Harvester, 1);
        Assert.True(closing.Commit(_ => new LedgerHoldings()).Ok);
        Assert.Equal(OwnedInstance, world.LedgerForTests.MaxInstanceId);
        Assert.True(OwnedInstance < world.NextItemObjectIdForTests);

        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(session, store, world.SessionOwner, 1, "boot", "Killer", 0);
        Assert.Equal(CreateCharacterStatus.Ok,
            store.TryAddCharacter("boot", "Killer", classId: 0, race: 0, sex: 0, out _, level: 1));
        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
        Assert.True(world.TryGetLivePlayer(session, out var killer));

        world.DropDeathLootForTest(MobiusDropTestSeed.TrainingHallGremlinNpcId, killer.X, killer.Y, killer.Z, killer);

        var lootTx = journal.Entries.Select(e => e.Transaction).Last(tx => tx.Kind == LedgerTxKind.Loot);
        var groundPost = Assert.Single(lootTx.Postings, p => p.Account.Container == LedgerContainer.Ground);
        Assert.True(groundPost.Account.OwnerId > OwnedInstance);
        Assert.DoesNotContain(OwnedInstance, groundPost.InstanceIds);
    }

    /// <summary>
    /// The highest id is monotonic across a restart too: the journal replays it from every entry, closed owners
    /// included, so a delete closure never lets the allocator hand a spent id out again.
    /// </summary>
    [Fact]
    public void Closing_the_owner_of_the_highest_id_keeps_the_floor_above_it_after_a_restart()
    {
        var durable = new List<LedgerEntry>();
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("boot", "h", "s", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok,
            store.TryAddCharacter("boot", "Keeper", classId: 0, race: 0, sex: 0, out var keeper, level: 1));

        // The closure goes through the journal's hand-off, the way the drain writes it.
        var journaled = new StoredStateAuditTests.TxJournal(durable);
        SeedJournalWithInstance(journaled, keeper.Id, OwnedInstance);
        journaled.Flush();

        var first = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            ledgerJournal: journaled,
            spawnRandom: new Random(MobiusDropTestSeed.DefaultSeed)
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        Assert.Equal(OwnedInstance, first.LedgerForTests.MaxInstanceId);

        var bag = LedgerAccount.Inventory(keeper.Id);
        var closing = new LedgerMove(first.LedgerForTests, () => new LedgerTxId(2, 0), LedgerTxKind.OwnerDeleted, 0,
            keeper.Id, 2);
        closing.Observe(bag, first.LedgerForTests.HoldingsOf(bag));
        closing.Post(bag, Harvester, -1, [OwnedInstance]);
        closing.Post(LedgerAccount.Of(SystemAccount.Destroyed), Harvester, 1);
        Assert.True(closing.Commit(_ => new LedgerHoldings()).Ok);

        // Out of the buffer, as the host does before a restart: the same rows the drain writes in its transaction.
        journaled.Flush();
        Assert.Contains(durable, entry => entry.Transaction.Kind == LedgerTxKind.OwnerDeleted);

        // Restart: the new world replays the durable rows, which now include the closure.
        var second = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            ledgerJournal: journaled,
            spawnRandom: new Random(MobiusDropTestSeed.DefaultSeed)
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        Assert.Equal(OwnedInstance, second.LedgerForTests.MaxInstanceId);
        Assert.True(OwnedInstance < second.NextItemObjectIdForTests);
    }

    static MemoryLedgerJournal SeedJournalWithInstance(int instanceId)
    {
        var journal = new MemoryLedgerJournal();
        SeedJournalWithInstance(journal, 99, instanceId);
        return journal;
    }

    static void SeedJournalWithInstance(ILedgerJournal journal, int owner, int instanceId)
    {
        var ledger = new EconomyLedger(journal, 100);
        var move = new LedgerMove(ledger, () => new LedgerTxId(1, 0), LedgerTxKind.QuestReward, 0, owner, 1);
        var bag = LedgerAccount.Inventory(owner);
        var quests = LedgerAccount.Of(SystemAccount.Quests);
        var empty = new LedgerHoldings();
        var after = new LedgerHoldings().AddPiece(Harvester, instanceId);
        move.Observe(bag, empty);
        ZoneWorld.PostChange(move, bag, empty, after, quests);
        Assert.True(move.Commit(a => a.Equals(bag) ? after : new LedgerHoldings()).Ok);
    }
}
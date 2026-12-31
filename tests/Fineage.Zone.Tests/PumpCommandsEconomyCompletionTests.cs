using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Zone;
using Fineage.Zone.Geo;
using Fineage.Zone.Interest;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// <see cref="ZoneWorld.PumpCommandsAsync"/> used to wake only on the next command. A load-test enter dirties the bag
/// (<see cref="ZoneWorld.ApplyLoadTestCombatProfile"/> → <see cref="ZoneWorld.SaveInventory"/>), the economy worker
/// finishes on another thread, and the enter reply stays on the completion queue until something drains it. Production
/// drains every simulation tick; the test stand did not, so the client waited 60s with no further packets.
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class PumpCommandsEconomyCompletionTests
{
    [Fact]
    public async Task Pump_drains_economy_completion_while_loadbot_enter_waits_without_another_command()
    {
        var journal = new DelayedLedgerJournal();
        var store = MemoryAccountStore.InMemory();
        string zoneId = ZoneHandoffTestKit.AllocateZoneId();
        var loadTest = new LoadTestCombatSettings(enabled: true, teleportEnabled: false, accountPrefix: "loadbot");
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTest,
            expertisePenalty: true,
            trainerSpLearn: true,
            aoi: new RangeAoi(NetMoveVisibilityRig.Range),
            accounts: store,
            spawnCatalog: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                [SpawnCatalog.DefaultMapId] = new(SpawnCatalog.DefaultMapId, true, [])
            }),
            geo: GeoEngine.Empty,
            ledgerJournal: journal,
            allowAmbientBoats: false,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.SessionOwner = zoneId;
        var handoff = ZoneHandoffTestKit.HandoffStore(store, world);

        await using var host = await NetZoneHost.StartAsync(world, store, handoff);
        var lobby = new LoginService(
            store, handoff, WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        lobby.Register("loadbot1", "passpass1234");
        var created = lobby.CreateHuman("loadbot1", "Loadbot1", HumanClasses.Fighter,
            race: HumanClasses.RaceHuman, sex: HumanClasses.SexMale);
        Assert.True(created.Ok, created.Code);
        var play = lobby.Play("loadbot1", "passpass1234", "Loadbot1", HumanClasses.Fighter);
        Assert.True(play.Ok && play.Value != null);

        await using var session = await host.ConnectAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await session.HelloAsync(deadline.Token);
        await session.AuthWithTicketAsync(play.Value!.Account, play.Value.Token, deadline.Token);

        var enter = session.EnterWorldAsync(deadline.Token);

        Assert.True(journal.CommitEntered.Wait(TimeSpan.FromSeconds(10)), "economy commit never reached the journal");
        Assert.False(enter.IsCompleted, "enter completed before the delayed economy commit finished");

        journal.CommitRelease.Set();
        await enter.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotEqual(0UL, session.EnteredEntityValue);
    }

    sealed class DelayedLedgerJournal : ILedgerJournal
    {
        readonly MemoryLedgerJournal _inner = new();

        public ManualResetEventSlim CommitEntered { get; } = new(false);
        public ManualResetEventSlim CommitRelease { get; } = new(false);

        public IReadOnlyList<LedgerEntry> ReadAll() => _inner.ReadAll();
        public void Append(LedgerEntry entry) => _inner.Append(entry);
        public void Flush() => _inner.Flush();
        public int PendingFlushCount => _inner.PendingFlushCount;

        public void CommitWith(Action<IReadOnlyList<LedgerEntry>> write)
        {
            CommitEntered.Set();
            if (!CommitRelease.Wait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("economy test journal: CommitRelease never signaled");
            ((ILedgerJournal)_inner).CommitWith(write);
        }

        public void CommitThrough(long position, Action<IReadOnlyList<LedgerEntry>> write)
        {
            CommitEntered.Set();
            if (!CommitRelease.Wait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("economy test journal: CommitRelease never signaled");
            ((ILedgerJournal)_inner).CommitThrough(position, write);
        }
    }
}
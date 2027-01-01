using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.LoadTest.Travel;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class InventoryPersistenceInvariantTests
{
    [Fact]
    public void Different_bots_do_not_share_inventory_baseline()
    {
        var invariant = new InventoryPersistenceInvariant();
        var now = DateTimeOffset.UtcNow;
        var snapRich = Snapshot(adena: 10_000);
        var snapPoor = Snapshot(adena: 0);

        var richCtx = StubContext(0);
        var poorCtx = StubContext(1);
        richCtx.Ledger.Note(QaInventoryChangeCause.Initial, "enter");
        poorCtx.Ledger.Note(QaInventoryChangeCause.Initial, "enter");

        Assert.Empty(invariant.Check(richCtx, snapRich, now));
        Assert.Empty(invariant.Check(poorCtx, snapPoor, now));
        Assert.Empty(invariant.Check(richCtx, snapRich, now.AddSeconds(1)));
        Assert.Empty(invariant.Check(poorCtx, snapPoor, now.AddSeconds(1)));
    }

    static QaBehaviorContext StubContext(int botId)
    {
        var scenario = new QaScenario
        {
            Name = "inv-test",
            BotCount = 2,
            CommandTimeoutSeconds = 30,
            Seed = 1,
            ClassId = 0,
            Race = 0
        };
        var load = new LoadScenario
        {
            Name = "inv-test",
            BotCount = 2,
            AccountPrefix = "qainv",
            Password = "test"
        };
        var bot = new FineageBotClient(load, botId, new BotStats { BotId = botId }, new BotPeerDirectory());
        return new QaBehaviorContext(
            scenario,
            bot,
            new NoopChannel(botId),
            new Random(1),
            new QaInventoryLedger());
    }

    static QaWorldSnapshot Snapshot(long adena) =>
        new(
            1,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            10,
            0,
            0,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], adena, 10),
            [],
            DateTimeOffset.UtcNow);

    sealed class NoopChannel(int botId) : IQaActionChannel
    {
        public int BotId => botId;
        public QaTraceRingBuffer Trace { get; } = new();
        public IReadOnlyList<QaPendingCommand> PendingCommands => [];

        public Task<QaWorldSnapshot> ObserveAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<QaActionResult> MoveToAsync(int x, int y, int z, TimeSpan budget, CancellationToken ct, int arrivalRadius = 200) =>
            throw new NotSupportedException();
        public Task<QaActionResult> AttackAsync(int targetObjectId, TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<QaActionResult> AttackUntilKillAsync(int targetObjectId, TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<QaActionResult> PickupAsync(int groundObjectId, TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<QaActionResult> UseItemAsync(int inventoryObjectId, TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<QaActionResult> SitRestAsync(TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<QaActionResult> ReviveToVillageAsync(TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<QaActionResult> RelogAsync(TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<QaActionResult> QuestDialogAsync(
            int npcTemplateId,
            int questId,
            int? expectCond,
            int? expectItemId,
            string? linkLabelContains,
            TimeSpan budget,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<QaActionResult> GatekeeperTravelAsync(
            int gatekeeperNpcTemplateId,
            string teleportList,
            int destinationId,
            TeleportDestination expected,
            int expectedAdenaFee,
            TimeSpan budget,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<QaActionResult> BuyFromMerchantAsync(
            int merchantNpcTemplateId,
            int buyListId,
            int itemId,
            int count,
            QaInventoryLedger ledger,
            TimeSpan budget,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<QaActionResult> EnableAutoSoulshotAsync(
            int shotItemId,
            bool enable,
            TimeSpan budget,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<QaActionResult> VerifyShotConsumptionAsync(
            int shotItemId,
            int targetObjectId,
            TimeSpan budget,
            CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
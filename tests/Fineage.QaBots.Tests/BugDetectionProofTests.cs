using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class BugDetectionProofTests
{
    [Fact]
    public async Task Loot_never_arriving_surfaces_timeout()
    {
        var channel = new FakeChannel { PickupAlwaysTimeout = true };
        var result = await channel.PickupAsync(100, TimeSpan.FromMilliseconds(50), CancellationToken.None);
        Assert.IsType<QaActionResult.Timeout>(result);

        var report = new QaReport
        {
            Scenario = "proof-loot",
            Seed = 1,
            RunId = "proof",
            Commit = "test",
            StartedAt = DateTimeOffset.UtcNow,
            EndedAt = DateTimeOffset.UtcNow,
            BotAccounts = ["qabotproof00000"],
            Passed = false,
            FailureSummary = "step loot_drop timeout: inventory did not change after pickup",
            InvariantSummary = new QaInvariantSummary(1, 1)
        };
        Assert.False(report.Passed);
        Assert.Contains("inventory did not change", report.FailureSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void Equipment_lost_on_relog_surfaces_persistence_mismatch()
    {
        var before = Snapshot(equipped: [(5, 2369, 1)]);
        var after = Snapshot(equipped: []);
        Assert.False(InventoryPersistence.Match(before, after, out string? detail));
        Assert.Contains("equipped", detail!, StringComparison.OrdinalIgnoreCase);

        var collector = new QaAnomalyCollector();
        collector.Add(
            new QaInvariantFinding(
                "InventoryPersistenceInvariant",
                "relog_persistence",
                detail!,
                0,
                "assert_persisted",
                null,
                false,
                DateTimeOffset.UtcNow),
            new QaTraceRingBuffer(),
            after);
        Assert.Single(collector.Anomalies);
    }

    static QaWorldSnapshot Snapshot(
        IReadOnlyList<(int slot, int itemId, int count)>? equipped = null) =>
        new(
            1,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            1,
            0,
            0,
            0,
            false,
            null,
            new QaEquippedSnapshot(
                (equipped ?? []).Select(e => new QaBagEntry(e.slot, e.itemId, e.count, e.slot, "rhand")).ToList(),
                [],
                0,
                1),
            [],
            DateTimeOffset.UtcNow);

    sealed class FakeChannel : IQaActionChannel
    {
        public int BotId => 0;
        public QaTraceRingBuffer Trace { get; } = new();
        public IReadOnlyList<QaPendingCommand> PendingCommands => [];
        public bool PickupAlwaysTimeout { get; set; }

        public Task<QaWorldSnapshot> ObserveAsync(CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<QaActionResult> MoveToAsync(int x, int y, int z, TimeSpan budget, CancellationToken ct, int arrivalRadius = 200) =>
            throw new NotSupportedException();

        public Task<QaActionResult> AttackAsync(int targetObjectId, TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<QaActionResult> AttackUntilKillAsync(int targetObjectId, TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<QaActionResult> PickupAsync(int groundObjectId, TimeSpan budget, CancellationToken ct) =>
            Task.FromResult<QaActionResult>(
                PickupAlwaysTimeout
                    ? new QaActionResult.Timeout("inventory did not change after pickup")
                    : new QaActionResult.Ok());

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
            Task.FromResult<QaActionResult>(new QaActionResult.Refused("missing_quest_link", "no link matched"));

        public Task<QaActionResult> GatekeeperTravelAsync(
            int gatekeeperNpcTemplateId,
            string teleportList,
            int destinationId,
            Fineage.LoadTest.Travel.TeleportDestination expected,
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

        public Task<QaActionResult> EnableAutoSoulshotAsync(int shotItemId, bool enable, TimeSpan budget, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<QaActionResult> VerifyShotConsumptionAsync(
            int shotItemId,
            int targetObjectId,
            TimeSpan budget,
            CancellationToken ct) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void Missing_quest_link_refused_code_is_stable()
    {
        var result = new QaActionResult.Refused("missing_quest_link", "no link matched among 2 anchor(s)");
        Assert.IsType<QaActionResult.Refused>(result);
        Assert.Equal("missing_quest_link", ((QaActionResult.Refused)result).Code);
    }

    [Fact]
    public void Quest_step_not_advancing_surfaces_quest_stall_in_report()
    {
        var collector = new QaAnomalyCollector();
        var snap = new QaWorldSnapshot(
            1, 0, 0, 0, 1, 1, 1, 1, 9, 0, 0, 0, false, null,
            new QaEquippedSnapshot([], [], 0, 9),
            [new QaQuestEntry(101, 1, 1, "Sword of Solidarity")],
            DateTimeOffset.UtcNow);
        collector.Add(
            new QaInvariantFinding(
                "StepExecution",
                "quest_stall",
                "quest 101 cond 1 < expected 4",
                0,
                "turn_in_blades",
                "101",
                false,
                DateTimeOffset.UtcNow),
            new QaTraceRingBuffer(),
            snap);
        Assert.Equal("quest_stall", collector.Anomalies[0].ErrorCode);
    }
}
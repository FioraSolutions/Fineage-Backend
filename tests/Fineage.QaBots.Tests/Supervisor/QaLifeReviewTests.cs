using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Supervisor;
using Fineage.QaBots.Supervisor.LifeReview;
using Xunit;

namespace Fineage.QaBots.Tests.Supervisor;

public sealed class QaLifeReviewIntervalTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("abc")]
    public void Invalid_interval_fails_fast(string raw)
    {
        Assert.Throws<InvalidOperationException>(() => QaLifeReviewInterval.Parse(raw));
    }
}

public sealed class OfflineLifeReviewEvaluatorTests
{
    [Fact]
    public void Shopping_bot_zero_xp_is_no_issue_found()
    {
        var request = SampleRequest(
            huntExpected: false,
            netExp: 0,
            incomplete: false,
            huntActive: TimeSpan.Zero);
        var response = OfflineLifeReviewEvaluator.Evaluate(request);
        Assert.Equal("no_issue_found", response.Verdict);
        Assert.False(response.Suspicious);
        Assert.DoesNotContain("natural", response.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Hunt_with_zero_xp_is_suspicious_when_window_complete()
    {
        var request = SampleRequest(
            huntExpected: true,
            netExp: 0,
            incomplete: false,
            huntActive: TimeSpan.FromMinutes(8));
        var response = OfflineLifeReviewEvaluator.Evaluate(request);
        Assert.True(response.Suspicious);
        Assert.Equal("zero_xp_while_hunting", response.Verdict);
    }

    [Fact]
    public void Outside_location_is_not_catalog_error_by_itself()
    {
        var digest = BaseDigest(
            huntExpected: false,
            netExp: 100,
            incomplete: true,
            huntActive: TimeSpan.FromMinutes(1),
            zones: ["outside", "outside"]);
        var response = OfflineLifeReviewEvaluator.Evaluate(SampleWithDigest(digest));
        Assert.Equal("no_issue_found", response.Verdict);
    }

    [Fact]
    public void Catalog_error_is_suspicious()
    {
        var digest = BaseDigest(
            huntExpected: true,
            netExp: 0,
            incomplete: false,
            huntActive: TimeSpan.FromMinutes(1),
            zones: ["catalog_error"],
            catalogError: "unknown hunting ground id 'missing'");
        var response = OfflineLifeReviewEvaluator.Evaluate(SampleWithDigest(digest));
        Assert.Equal("catalog_error", response.Verdict);
        Assert.True(response.Suspicious);
    }

    static QaLifeReviewRequest SampleRequest(
        bool huntExpected,
        long netExp,
        bool incomplete,
        TimeSpan huntActive) =>
        SampleWithDigest(BaseDigest(huntExpected, netExp, incomplete, huntActive, ["ti_gremlins"]));

    static QaLifeReviewDigest BaseDigest(
        bool huntExpected,
        long netExp,
        bool incomplete,
        TimeSpan huntActive,
        IReadOnlyList<string> zones,
        string? catalogError = null)
    {
        DateTimeOffset start = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        return new QaLifeReviewDigest(
            start,
            start.AddMinutes(30),
            incomplete,
            10,
            10,
            0,
            netExp,
            netExp * 2,
            -1200,
            0,
            0,
            zones,
            zones[^1],
            TimeSpan.Zero,
            0,
            huntExpected,
            huntActive,
            catalogError is not null,
            catalogError);
    }

    static QaLifeReviewRequest SampleWithDigest(QaLifeReviewDigest digest) =>
        new()
        {
            RunId = "run-1",
            Commit = "cafebabe",
            Scenario = "test",
            Seed = 1,
            BotId = 0,
            Digest = digest,
            EndSnapshot = new QaSupervisorSnapshot(10, 0, 0, 0, 0, 1, 1, 1, 1, 0, false, null, 0, 0),
            HighSignalEvents = []
        };
}

public sealed class QaLifeReviewTrackerAccountingTests
{
    [Fact]
    public void Relog_within_window_accumulates_xp_and_relog_count()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaLifeReviewTracker(TimeSpan.FromMinutes(30));
        var ctx = TestContexts.Minimal(0, "grind");
        var snap1 = LifeReviewTestSnapshots.At(0, 0, level: 5, exp: 1000);
        tracker.EnsureWindowOpen(ctx, snap1, time.GetUtcNow());
        tracker.ObserveStep(ctx, snap1, new GrindHuntingGroundBehavior(), time);

        var snap2 = snap1 with { Exp = 1500 };
        tracker.ObserveStep(ctx, snap2, new GrindHuntingGroundBehavior(), time);
        tracker.NoteRelog(ctx, snap2 with { Exp = 200 }, time);

        var snap3 = snap2 with { Exp = 600 };
        tracker.ObserveStep(ctx, snap3, new GrindHuntingGroundBehavior(), time);
        var digest = tracker.CloseWindow(snap3, time.GetUtcNow(), forceIncomplete: false);

        Assert.Equal(1, digest.Relogs);
        Assert.Equal(900, digest.NetExpDelta);
    }

    [Fact]
    public void Death_xp_loss_reduces_net_xp()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaLifeReviewTracker(TimeSpan.FromMinutes(30));
        var ctx = TestContexts.Minimal(0, "grind");
        var snap = LifeReviewTestSnapshots.At(0, 0, level: 10, exp: 10_000);
        tracker.EnsureWindowOpen(ctx, snap, time.GetUtcNow());
        tracker.ObserveStep(ctx, snap with { Exp = 12_000 }, new FightNpcBehavior(), time);
        var digest = tracker.CloseWindow(snap with { Exp = 9_000 }, time.GetUtcNow(), false);
        Assert.Equal(9_000 - 10_000, digest.NetExpDelta);
    }

    [Fact]
    public void Level_up_is_counted()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaLifeReviewTracker(TimeSpan.FromMinutes(30));
        var ctx = TestContexts.Minimal(0, "grind");
        var snap = LifeReviewTestSnapshots.At(0, 0, level: 9, exp: 100);
        tracker.EnsureWindowOpen(ctx, snap, time.GetUtcNow());
        tracker.ObserveStep(ctx, snap with { Level = 10, Exp = 200 }, new GrindHuntingGroundBehavior(), time);
        var digest = tracker.CloseWindow(snap with { Level = 10, Exp = 250 }, time.GetUtcNow(), false);
        Assert.Equal(1, digest.LevelUps);
    }

    [Fact]
    public void Short_run_marked_incomplete_window()
    {
        var time = new FakeTimeProvider();
        var tracker = new QaLifeReviewTracker(TimeSpan.FromMinutes(30));
        var ctx = TestContexts.Minimal(0, "shop");
        var snap = LifeReviewTestSnapshots.At(0, 0);
        tracker.EnsureWindowOpen(ctx, snap, time.GetUtcNow());
        tracker.ObserveStep(ctx, snap, new BuyMerchantSupplyBehavior(), time);
        var digest = tracker.CloseWindow(snap, time.GetUtcNow(), forceIncomplete: true);
        Assert.True(digest.IncompleteWindow);
        Assert.False(digest.HuntExpected);
    }
}

public sealed class QaLifeReviewHostTests
{
    [Fact]
    public async Task Fifty_bots_write_distinct_review_files()
    {
        string reviewDir = Path.Combine(Path.GetTempPath(), "qa-life-review-" + Guid.NewGuid().ToString("N"));
        string reproDir = Path.Combine(Path.GetTempPath(), "qa-life-repro-" + Guid.NewGuid().ToString("N"));
        var host = new QaLifeReviewHost(new QaLifeReviewWriter(reviewDir), new QaReproReportWriter(reproDir));
        var tasks = Enumerable.Range(0, 50).Select(botId =>
        {
            var digest = new QaLifeReviewDigest(
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddMinutes(5),
                true,
                1,
                1,
                0,
                0,
                0,
                0,
                0,
                0,
                ["outside"],
                "outside",
                TimeSpan.Zero,
                0,
                false,
                TimeSpan.Zero,
                false,
                null);
            host.TryEnqueue(new QaLifeReviewRequest
            {
                RunId = "r",
                Commit = "c",
                Scenario = "s",
                Seed = 1,
                BotId = botId,
                Digest = digest,
                EndSnapshot = new QaSupervisorSnapshot(1, 0, 0, 0, 0, 1, 1, 1, 1, 0, false, null, 0, 0),
                HighSignalEvents = []
            });
            return Task.CompletedTask;
        });
        await Task.WhenAll(tasks);
        await host.DrainAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Equal(50, Directory.GetFiles(reviewDir, "qa-life-review-*.json").Length);
        Assert.Empty(Directory.GetFiles(reproDir, "qa-repro-*.json"));
    }
}

static class LifeReviewTestSnapshots
{
    public static QaWorldSnapshot At(int x, int y, int level = 1, int hp = 100, long exp = 0) =>
        new(
            1,
            x,
            y,
            0,
            hp,
            Math.Max(hp, 1),
            50,
            50,
            level,
            0,
            exp,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, level),
            [],
            DateTimeOffset.UtcNow);
}
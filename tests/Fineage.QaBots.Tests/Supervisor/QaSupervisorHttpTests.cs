using System.Net;
using System.Text;
using System.Text.Json;
using Fineage.QaBots;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Supervisor;

public sealed class QaSupervisorHttpSettingsTests
{
    [Fact]
    public void Default_per_call_timeout_is_five_seconds_for_drain_budget_headroom()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), QaSupervisorHttpSettings.DefaultRequestTimeout);
        Assert.Equal(
            TimeSpan.FromSeconds(5),
            new QaSupervisorHttpSettings
            {
                Endpoint = new Uri("http://127.0.0.1:9/evaluate"),
                BearerToken = string.Concat("aaaaaaaa", "bbbbbbbb", "cccccccc", "dddddddd")
            }.RequestTimeout);
    }
}

public sealed class QaSupervisorHttpUrlPolicyTests
{
    [Fact]
    public void Rejects_plain_http_on_non_loopback()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            QaSupervisorHttpUrlPolicy.ValidateSchemeAndHost(new Uri("http://example.com/supervisor")));
        Assert.Contains("https", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Allows_http_on_localhost()
    {
        QaSupervisorHttpUrlPolicy.ValidateSchemeAndHost(new Uri("http://127.0.0.1:9/evaluate"));
    }
}

public sealed class QaSupervisorBearerTokenTests
{
    [Fact]
    public void Invalid_token_fails_at_startup_without_echoing_secret()
    {
        string bad = "tooshort";
        var ex = Assert.Throws<InvalidOperationException>(() => QaSupervisorBearerToken.ValidateAndNormalize(bad));
        Assert.DoesNotContain(bad, ex.Message);
        Assert.Contains("length", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class QaSupervisorHttpSecurityTests
{
    static string DummyToken() =>
        string.Concat("aaaaaaaa", "bbbbbbbb", "cccccccc", "dddddddd");

    [Fact]
    public async Task Redirect_response_is_rejected()
    {
        string token = DummyToken();
        var handler = new StubHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://evil.example/steal") }
            }));
        var settings = ValidSettings(token);
        using var client = new HttpClient(handler);
        using var supervisor = new HttpAiSupervisor(settings, client);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            supervisor.EvaluateAnomalyAsync(QaSupervisorSamples.Request("x"), CancellationToken.None).AsTask());
        Assert.Contains("redirect", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(token, ex.Message);
    }

    [Fact]
    public async Task Oversized_response_is_rejected()
    {
        const int maxBytes = 1024;
        var settings = ValidSettings(DummyToken(), maxBytes);
        var handler = new StubHttpHandler((_, _) =>
        {
            byte[] body = new byte[maxBytes + 1];
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(body)
            });
        });
        using var client = new HttpClient(handler);
        using var supervisor = new HttpAiSupervisor(settings, client);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            supervisor.EvaluateAnomalyAsync(QaSupervisorSamples.Request("x"), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task Http_500_triggers_fallback_with_offline_intact()
    {
        var rate = new QaSupervisorRateLimiter();
        var handler = new StubHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("server error", Encoding.UTF8, "text/plain")
            }));
        using var hybrid = Hybrid(handler, rate);
        var response = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("displacement_stall"),
            CancellationToken.None);
        Assert.Equal("inconclusive", response.Classification);
        Assert.Equal("offline_fallback", response.Source);
        Assert.Equal(1, rate.ExternalCallsStarted);
        Assert.Equal(1, rate.ExternalCallsCompleted);
    }

    [Fact]
    public async Task Broken_json_triggers_offline_fallback()
    {
        var rate = new QaSupervisorRateLimiter();
        var handler = new StubHttpHandler((_, _) => OkBytes("{ not-json"u8.ToArray()));
        using var hybrid = Hybrid(handler, rate);
        var response = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("displacement_stall"),
            CancellationToken.None);
        Assert.Equal("offline_fallback", response.Source);
    }

    [Fact]
    public async Task Unknown_classification_maps_to_inconclusive_without_http_failure()
    {
        var rate = new QaSupervisorRateLimiter();
        var handler = new StubHttpHandler((_, _) => OkJson("""{"classification":"alien_signal","summary":"nope"}"""));
        using var hybrid = Hybrid(handler, rate);
        var response = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("displacement_stall"),
            CancellationToken.None);
        Assert.Equal("http", response.Source);
        Assert.Equal("inconclusive", response.Classification);
    }

    [Fact]
    public async Task Slow_body_read_times_out()
    {
        var rate = new QaSupervisorRateLimiter();
        var settings = ValidSettings(DummyToken(), requestTimeout: TimeSpan.FromMilliseconds(80));
        var handler = new StubHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new SlowHttpContent(delayPerRead: TimeSpan.FromMilliseconds(50), totalBytes: 64)
            }));
        using var client = new HttpClient(handler);
        using var hybrid = new HybridHttpOfflineSupervisor(
            settings,
            rate,
            client);
        var response = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("displacement_stall"),
            CancellationToken.None);
        Assert.Equal("offline_fallback", response.Source);
    }

    [Fact]
    public void Error_with_token_is_sanitized_before_logging()
    {
        string token = DummyToken();
        Uri endpoint = new("http://127.0.0.1:9/evaluate");
        string raw = string.Concat("auth failed bearer ", token, " url=", endpoint.AbsoluteUri);
        string safe = QaSupervisorHttpSecrets.SanitizeForLog(raw, token, endpoint);
        Assert.DoesNotContain(token, safe);
        Assert.DoesNotContain(endpoint.AbsoluteUri, safe);
        Assert.Contains("redacted", safe, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SanitizeForLog_strips_line_breaks_and_caps_length()
    {
        string padded = new string('x', 400);
        string raw = string.Concat("line1\nline2\r\n", padded);
        string safe = QaSupervisorHttpSecrets.SanitizeForLog(raw, "", null);
        Assert.DoesNotContain('\n', safe);
        Assert.DoesNotContain('\r', safe);
        Assert.True(safe.Length <= QaSupervisorHttpSecrets.MaxLogMessageChars);
    }

    [Fact]
    public async Task Realistic_finding_payload_is_accepted_by_outbound_guard()
    {
        byte[]? postedBody = null;
        var handler = new StubHttpHandler(async (request, _) =>
        {
            postedBody = await request.Content!.ReadAsByteArrayAsync();
            return await QaSupervisorHttpSecurityTests.OkJson(
                """{"classification":"inconclusive","summary":"normal play stall"}""");
        });
        using var supervisor = new HttpAiSupervisor(
            ValidSettings(DummyToken()),
            new HttpClient(handler));
        var request = QaSupervisorSamples.RealisticDisplacementStall();
        var response = await supervisor.EvaluateAnomalyAsync(request, CancellationToken.None);
        Assert.Equal("inconclusive", response.Classification);
        Assert.NotNull(postedBody);
        Assert.True(postedBody!.Length > 0);
        string json = Encoding.UTF8.GetString(postedBody);
        QaSupervisorArtifactGuard.ThrowIfForbiddenContent(json);
    }

    [Fact]
    public void Call_limit_rejects_33rd_external_call()
    {
        var rate = new QaSupervisorRateLimiter();
        for (int i = 0; i < QaSupervisorRateLimiter.MaxExternalCallsPerRun; i++)
            Assert.True(rate.TryAcquireExternalCall());
        Assert.False(rate.TryAcquireExternalCall());
        Assert.Equal(QaSupervisorRateLimiter.MaxExternalCallsPerRun, rate.ExternalCallsStarted);
    }

    public static QaSupervisorHttpSettings ValidSettings(
        string token,
        int maxBytes = QaSupervisorHttpSettings.DefaultMaxResponseBytes,
        TimeSpan? requestTimeout = null) =>
        new()
        {
            Endpoint = new Uri("http://127.0.0.1:9/evaluate"),
            BearerToken = QaSupervisorBearerToken.ValidateAndNormalize(token),
            MaxResponseBytes = maxBytes,
            RequestTimeout = requestTimeout ?? TimeSpan.FromSeconds(2)
        };

    static HybridHttpOfflineSupervisor Hybrid(StubHttpHandler handler, QaSupervisorRateLimiter rate) =>
        new(
            ValidSettings(DummyToken()),
            rate,
            new HttpClient(handler));

    public static Task<HttpResponseMessage> OkJson(string json) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

    static Task<HttpResponseMessage> OkBytes(byte[] body) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(body)
        });
}

public sealed class QaSupervisorClassificationPolicyTests
{
    [Fact]
    public void Oracle_mismatch_beats_ai_server_bug_opinion()
    {
        string merged = QaSupervisorClassificationPolicy.MergeClassification(
            offlineClassification: "server_bug",
            httpClassification: "inconclusive",
            oracleProven: true);
        Assert.Equal("server_bug", merged);
        Assert.True(QaSupervisorClassificationPolicy.ServerBugFailsRun(merged, oracleProven: true));
    }

    [Fact]
    public async Task BuildReport_passes_when_hybrid_merges_ai_server_bug_to_inconclusive()
    {
        var rate = new QaSupervisorRateLimiter();
        var handler = new StubHttpHandler((_, _) =>
            QaSupervisorHttpSecurityTests.OkJson("""{"classification":"server_bug","summary":"ai thinks bug"}"""));
        using var hybrid = new HybridHttpOfflineSupervisor(
            QaSupervisorHttpSecurityTests.ValidSettings(
                string.Concat("cccccccc", "dddddddd", "eeeeeeee", "ffffffff")),
            rate,
            new HttpClient(handler));
        var aiResponse = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("displacement_stall"),
            CancellationToken.None);
        Assert.Equal("inconclusive", aiResponse.Classification);
        Assert.Equal("http", aiResponse.Source);
        Assert.False(QaSupervisorClassificationPolicy.ServerBugFailsRun(aiResponse.Classification, oracleProven: false));

        var collector = new QaAnomalyCollector();
        var report = QaRunCoordinator.BuildReport(
            new Fineage.QaBots.Scenarios.QaScenario { Name = "t", Seed = 1 },
            "run",
            "cafebabe",
            DateTimeOffset.UtcNow,
            [],
            collector,
            failure: null);
        Assert.True(report.Passed);
        Assert.Empty(report.Anomalies);
    }
}

public sealed class QaSupervisorHybridHttpTests
{
    static string DummyToken() =>
        string.Concat("feedface", "feedface", "feedface", "feedface");

    [Fact]
    public async Task Oracle_skips_http_and_keeps_offline_source()
    {
        var rate = new QaSupervisorRateLimiter();
        int calls = 0;
        var handler = new StubHttpHandler((_, _) =>
        {
            calls++;
            return QaSupervisorHttpSecurityTests.OkJson("""{"classification":"inconclusive","summary":"ai"}""");
        });
        using var hybrid = new HybridHttpOfflineSupervisor(
            QaSupervisorHttpSecurityTests.ValidSettings(DummyToken()),
            rate,
            new HttpClient(handler));
        var response = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("oracle_mismatch", oracle: true),
            CancellationToken.None);
        Assert.Equal("server_bug", response.Classification);
        Assert.Equal("offline", response.Source);
        Assert.Equal(0, calls);
        Assert.Equal(0, rate.ExternalCallsStarted);
    }

    [Fact]
    public async Task Forbidden_ai_summary_discarded_offline_preserved()
    {
        var rate = new QaSupervisorRateLimiter();
        var handler = new StubHttpHandler((_, _) =>
            QaSupervisorHttpSecurityTests.OkJson(
                """{"classification":"inconclusive","summary":"suspect session hijack at 192.168.0.5"}"""));
        using var hybrid = new HybridHttpOfflineSupervisor(
            QaSupervisorHttpSecurityTests.ValidSettings(DummyToken()),
            rate,
            new HttpClient(handler));
        var response = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("displacement_stall"),
            CancellationToken.None);
        Assert.Equal("offline_fallback", response.Source);
        Assert.Equal("inconclusive", response.Classification);
        Assert.Contains("inconclusive without LLM", response.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_swallowed_as_fallback()
    {
        var rate = new QaSupervisorRateLimiter();
        var handler = new StubHttpHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var hybrid = new HybridHttpOfflineSupervisor(
            QaSupervisorHttpSecurityTests.ValidSettings(DummyToken()),
            rate,
            new HttpClient(handler));
        using var cts = new CancellationTokenSource();
        Task<QaSupervisorResponse> eval = hybrid
            .EvaluateAnomalyAsync(QaSupervisorSamples.Request("displacement_stall"), cts.Token)
            .AsTask();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await eval);
    }
}

public sealed class QaSupervisorHostCancellationTests
{
    [Fact]
    public async Task Run_end_cancels_in_flight_evaluations_and_counts_them()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var supervisor = new HangingSupervisor(gate.Task);
        await using var host = new QaSupervisorHost(QaSupervisorMode.Offline, supervisor, reproWriter: null);
        host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall"), "cancel-me");
        await host.DrainAsync(TimeSpan.FromMilliseconds(100), CancellationToken.None);
        Assert.True(host.CanceledInFlightCount >= 1);
    }

    [Fact]
    public async Task Drain_writes_offline_repro_when_http_cancelled_at_run_end()
    {
        string reproDir = Path.Combine(Path.GetTempPath(), "qa-supervisor-http-cancel-" + Guid.NewGuid().ToString("N"));
        var repro = new QaReproReportWriter(reproDir);
        var rate = new QaSupervisorRateLimiter();
        var handler = new StubHttpHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var hybrid = new HybridHttpOfflineSupervisor(
            QaSupervisorHttpSecurityTests.ValidSettings(
                string.Concat("aaaa1111", "bbbb2222", "cccc3333", "dddd4444")),
            rate,
            new HttpClient(handler));
        await using var host = new QaSupervisorHost(QaSupervisorMode.Http, hybrid, repro, rate);
        host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall"), "http-cancel");
        await host.DrainAsync(TimeSpan.FromMilliseconds(150), CancellationToken.None);
        Assert.True(host.CanceledInFlightCount >= 1);
        Assert.Equal(0, host.UnfinishedEvaluationCount);
        string[] files = Directory.GetFiles(reproDir, "qa-repro-*.json");
        Assert.Single(files);
        string json = await File.ReadAllTextAsync(files[0]);
        Assert.Contains("offline_fallback", json, StringComparison.Ordinal);
        Assert.Contains("http-cancel", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Drain_writes_offline_repro_for_findings_still_in_queue()
    {
        string reproDir = Path.Combine(Path.GetTempPath(), "qa-supervisor-queue-" + Guid.NewGuid().ToString("N"));
        var repro = new QaReproReportWriter(reproDir);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var supervisor = new HangingSupervisor(gate.Task);
        await using var host = new QaSupervisorHost(QaSupervisorMode.Offline, supervisor, repro);
        for (int i = 0; i < 5; i++)
            host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall", botId: i), "queued-" + i);
        await host.DrainAsync(TimeSpan.FromMilliseconds(100), CancellationToken.None);
        gate.TrySetResult();
        await host.DrainAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.Equal(5, host.CanceledInFlightCount);
        Assert.Equal(0, host.UnfinishedEvaluationCount);
        Assert.Equal(5, Directory.GetFiles(reproDir, "qa-repro-*.json").Length);
    }

    [Fact]
    public async Task One_repro_write_failure_does_not_stop_subsequent_findings()
    {
        string reproDir = Path.Combine(Path.GetTempPath(), "qa-supervisor-repro-fail-" + Guid.NewGuid().ToString("N"));
        var inner = new QaReproReportWriter(reproDir);
        var repro = new FailOnceReproWriter(inner);
        await using var host = new QaSupervisorHost(
            QaSupervisorMode.Offline,
            new OfflineHeuristicSupervisor(),
            repro);
        host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall", botId: 1), "first-fail");
        host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall", botId: 2), "second-ok");
        await host.DrainAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.Equal(0, host.UnfinishedEvaluationCount);
        Assert.Single(Directory.GetFiles(reproDir, "qa-repro-*.json"));
    }

    [Fact]
    public async Task Host_enforces_max_concurrent_evaluations()
    {
        int inFlight = 0;
        int maxObserved = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var twoWorkersInside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var supervisor = new CountingHangingSupervisor(gate.Task, () =>
        {
            int now = Interlocked.Increment(ref inFlight);
            int snapshot;
            do
            {
                snapshot = maxObserved;
            } while (now > snapshot && Interlocked.CompareExchange(ref maxObserved, now, snapshot) != snapshot);
            if (now == QaSupervisorHost.MaxConcurrentEvaluations)
                twoWorkersInside.TrySetResult();
        }, () => Interlocked.Decrement(ref inFlight));
        await using var host = new QaSupervisorHost(QaSupervisorMode.Offline, supervisor, reproWriter: null);
        for (int i = 0; i < 4; i++)
            host.TryEnqueueDistinct(QaSupervisorSamples.Request("displacement_stall"), "k" + i);
        await twoWorkersInside.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(QaSupervisorHost.MaxConcurrentEvaluations, maxObserved);
        gate.TrySetResult();
        await host.DrainAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.Equal(QaSupervisorHost.MaxConcurrentEvaluations, maxObserved);
    }
}

public sealed class QaSupervisorStartupTests
{
    [Fact]
    public void Http_mode_validates_endpoint_and_token_at_startup()
    {
        string? oldMode = Environment.GetEnvironmentVariable("FINEAGE_QA_SUPERVISOR");
        string? oldUrl = Environment.GetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_ENDPOINT");
        string? oldToken = Environment.GetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_TOKEN");
        try
        {
            Environment.SetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_ENDPOINT", "http://127.0.0.1:9/evaluate");
            Environment.SetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_TOKEN", "bad");
            var ex = Assert.Throws<InvalidOperationException>(() =>
                QaSupervisorStartup.ValidateForRunner(QaSupervisorMode.Http));
            Assert.DoesNotContain("bad", ex.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_QA_SUPERVISOR", oldMode);
            Environment.SetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_ENDPOINT", oldUrl);
            Environment.SetEnvironmentVariable("FINEAGE_QA_SUPERVISOR_HTTP_TOKEN", oldToken);
        }
    }
}

sealed class StubHttpHandler : HttpMessageHandler
{
    readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

    public StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) =>
        _handler = handler;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        _handler(request, cancellationToken);
}

sealed class SlowHttpContent : HttpContent
{
    readonly TimeSpan _delayPerRead;
    readonly int _totalBytes;

    public SlowHttpContent(TimeSpan delayPerRead, int totalBytes)
    {
        _delayPerRead = delayPerRead;
        _totalBytes = totalBytes;
    }

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        byte[] chunk = new byte[8];
        int written = 0;
        while (written < _totalBytes)
        {
            await Task.Delay(_delayPerRead).ConfigureAwait(false);
            int n = Math.Min(chunk.Length, _totalBytes - written);
            await stream.WriteAsync(chunk.AsMemory(0, n)).ConfigureAwait(false);
            written += n;
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _totalBytes;
        return true;
    }
}

sealed class FailOnceReproWriter : IQaSupervisorReproWriter
{
    readonly IQaSupervisorReproWriter _inner;
    int _attempts;

    public FailOnceReproWriter(IQaSupervisorReproWriter inner) => _inner = inner;

    public Task<string?> TryWriteAsync(QaSupervisorReproDocument document, CancellationToken ct)
    {
        if (Interlocked.Increment(ref _attempts) == 1)
            throw new IOException("simulated repro write failure");
        return _inner.TryWriteAsync(document, ct);
    }
}

sealed class CountingHangingSupervisor : IAiSupervisor
{
    readonly Task _hang;
    readonly Action _onEnter;
    readonly Action _onExit;

    public CountingHangingSupervisor(Task hang, Action onEnter, Action onExit)
    {
        _hang = hang;
        _onEnter = onEnter;
        _onExit = onExit;
    }

    public async ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(
        QaSupervisorAnomalyRequest request,
        CancellationToken ct)
    {
        _onEnter();
        try
        {
            await _hang.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _onExit();
        }

        return new QaSupervisorResponse
        {
            Classification = "inconclusive",
            Summary = "never",
            Source = "offline"
        };
    }
}
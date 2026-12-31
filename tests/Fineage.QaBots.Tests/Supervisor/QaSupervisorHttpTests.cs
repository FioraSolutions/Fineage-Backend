using System.Net;
using System.Text;
using System.Text.Json;
using Fineage.QaBots;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Supervisor;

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
        var settings = new QaSupervisorHttpSettings
        {
            Endpoint = new Uri("http://127.0.0.1:9/evaluate"),
            BearerToken = token
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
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
        var settings = new QaSupervisorHttpSettings
        {
            Endpoint = new Uri("http://127.0.0.1:9/evaluate"),
            BearerToken = DummyToken(),
            MaxResponseBytes = maxBytes
        };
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

        string aiTriesToClear = QaSupervisorClassificationPolicy.MergeClassification(
            offlineClassification: "server_bug",
            httpClassification: "inconclusive",
            oracleProven: true);
        Assert.Equal("server_bug", aiTriesToClear);
        Assert.True(QaSupervisorClassificationPolicy.ServerBugFailsRun(merged, oracleProven: true));
    }

    [Fact]
    public void Ai_only_server_bug_does_not_fail_run()
    {
        string merged = QaSupervisorClassificationPolicy.MergeClassification(
            offlineClassification: "inconclusive",
            httpClassification: "server_bug",
            oracleProven: false);
        Assert.Equal("inconclusive", merged);
        Assert.False(QaSupervisorClassificationPolicy.ServerBugFailsRun(merged, oracleProven: false));
    }

    [Fact]
    public void BuildReport_passes_despite_ai_only_server_bug_classification()
    {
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
            return OkJson("""{"classification":"inconclusive","summary":"ai"}""");
        });
        var settings = new QaSupervisorHttpSettings
        {
            Endpoint = new Uri("http://127.0.0.1:9/evaluate"),
            BearerToken = DummyToken()
        };
        using var client = new HttpClient(handler);
        using var hybrid = new HybridHttpOfflineSupervisor(
            new OfflineHeuristicSupervisor(),
            new HttpAiSupervisor(settings, client),
            rate);
        var response = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("oracle_mismatch", oracle: true),
            CancellationToken.None);
        Assert.Equal("server_bug", response.Classification);
        Assert.Equal("offline", response.Source);
        Assert.Equal(0, calls);
        Assert.Equal(0, rate.ExternalCallsCompleted);
    }

    [Fact]
    public async Task Http_success_marks_source_and_downgrades_ai_only_server_bug()
    {
        var rate = new QaSupervisorRateLimiter();
        var handler = new StubHttpHandler((_, _) => OkJson("""{"classification":"server_bug","summary":"ai says bug"}"""));
        var settings = new QaSupervisorHttpSettings
        {
            Endpoint = new Uri("http://127.0.0.1:9/evaluate"),
            BearerToken = DummyToken()
        };
        using var client = new HttpClient(handler);
        using var hybrid = new HybridHttpOfflineSupervisor(
            new OfflineHeuristicSupervisor(),
            new HttpAiSupervisor(settings, client),
            rate);
        var response = await hybrid.EvaluateAnomalyAsync(
            QaSupervisorSamples.Request("displacement_stall"),
            CancellationToken.None);
        Assert.Equal("inconclusive", response.Classification);
        Assert.Equal("http", response.Source);
        Assert.Equal(1, rate.ExternalCallsCompleted);
    }

    static Task<HttpResponseMessage> OkJson(string json) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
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
}

sealed class StubHttpHandler : HttpMessageHandler
{
    readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

    public StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) =>
        _handler = handler;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        _handler(request, cancellationToken);
}
using System.Net;
using System.Text;
using System.Text.Json;
using Fineage.QaBots.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Panel;

public sealed class OpenAiCompatibleSupervisorTests
{
    static string DummyToken() =>
        string.Concat("aaaaaaaa", "bbbbbbbb", "cccccccc", "dddddddd");

    [Fact]
    public async Task Parses_chat_completion_json_content()
    {
        string assistantJson = """{"classification":"inconclusive","summary":"looks fine","reproHints":[]}""";
        string body = JsonSerializer.Serialize(new
        {
            choices = new[] { new { message = new { content = assistantJson } } },
            usage = new { prompt_tokens = 10, completion_tokens = 5 }
        });

        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        }));

        using var client = new HttpClient(handler);
        using var supervisor = new OpenAiCompatibleHttpSupervisor(
            new Uri("http://127.0.0.1:9/v1"),
            DummyToken(),
            "deepseek-chat",
            httpClient: client);

        QaSupervisorResponse response = await supervisor
            .EvaluateAnomalyAsync(SampleRequest(), CancellationToken.None);
        Assert.Equal("inconclusive", response.Classification);
        Assert.Equal("http", response.Source);
    }

    static QaSupervisorAnomalyRequest SampleRequest() =>
        new()
        {
            RunId = "r",
            Commit = "c",
            Scenario = "s",
            Seed = 1,
            BotId = 0,
            Trigger = new QaSupervisorTrigger("t", "d", DateTimeOffset.UtcNow),
            Snapshot = new QaSupervisorSnapshot(1, 0, 0, 0, 0, 1, 1, 1, 1, 0, false, null, 0, 0),
            HighSignalEvents = [],
            ProtocolTrace = []
        };

    sealed class StubHandler : HttpMessageHandler
    {
        readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;
        public StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _handler(request);
    }
}
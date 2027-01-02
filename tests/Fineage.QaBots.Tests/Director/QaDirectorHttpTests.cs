using System.Net;
using System.Text;
using System.Text.Json;
using Fineage.QaBots.Director;
using Fineage.QaBots.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Director;

public sealed class QaDirectorHttpTests
{
    static string DummyToken() =>
        string.Concat("aaaaaaaa", "bbbbbbbb", "cccccccc", "dddddddd");

    [Fact]
    public async Task Http_director_parses_goal_json_from_assistant_content()
    {
        string goalJson = """{"kind":"HuntGround","huntingGroundId":"ti_gremlins"}""";
        string wrapped = JsonSerializer.Serialize(new
        {
            choices = new[]
            {
                new
                {
                    message = new { content = goalJson },
                },
            },
            usage = new { prompt_tokens = 400, completion_tokens = 40 },
        });

        var handler = new DirectorStubHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(wrapped, Encoding.UTF8, "application/json")
            }));

        using var client = new HttpClient(handler);
        using var director = new OpenAiCompatibleQaLlmDirector(
            new Uri("http://127.0.0.1:9/v1"),
            DummyToken(),
            QaDirectorHttpDefaults.DefaultModel,
            httpClient: client);

        string? raw = await director.RequestGoalJsonAsync("""{"trigger":"PeriodicFallback"}""", CancellationToken.None);
        Assert.NotNull(raw);
        Assert.Contains("ti_gremlins", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Redirect_response_is_rejected()
    {
        var handler = new DirectorStubHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://evil.example/steal") }
            }));
        using var client = new HttpClient(handler);
        using var director = new OpenAiCompatibleQaLlmDirector(
            new Uri("http://127.0.0.1:9/v1"),
            DummyToken(),
            QaDirectorHttpDefaults.DefaultModel,
            httpClient: client);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            director.RequestGoalJsonAsync("{}", CancellationToken.None).AsTask());
        Assert.Contains("redirect", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(DummyToken(), ex.Message);
    }
}

sealed class DirectorStubHttpHandler : HttpMessageHandler
{
    readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

    public DirectorStubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) =>
        _handler = handler;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        _handler(request, cancellationToken);
}
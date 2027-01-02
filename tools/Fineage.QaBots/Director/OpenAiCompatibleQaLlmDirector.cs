using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Fineage.QaBots.Supervisor;

namespace Fineage.QaBots.Director;

public sealed class OpenAiCompatibleQaLlmDirector : IQaLlmDirector, IDisposable
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    readonly Uri _chatCompletionsEndpoint;
    readonly string _bearerToken;
    readonly string _model;
    readonly TimeSpan _requestTimeout;
    readonly int _maxResponseBytes;
    readonly Action<int, int>? _tokenUsageCallback;
    readonly HttpClient _http;
    readonly bool _ownsHttp;

    public OpenAiCompatibleQaLlmDirector(
        Uri providerBaseUrl,
        string bearerToken,
        string model,
        Action<int, int>? tokenUsageCallback = null,
        HttpClient? httpClient = null,
        TimeSpan? requestTimeout = null,
        int maxResponseBytes = QaSupervisorHttpSettings.DefaultMaxResponseBytes)
    {
        QaSupervisorHttpUrlPolicy.ValidateSchemeAndHost(providerBaseUrl);
        string baseText = providerBaseUrl.ToString().TrimEnd('/');
        _chatCompletionsEndpoint = new Uri($"{baseText}/chat/completions");
        _bearerToken = QaSupervisorBearerToken.ValidateAndNormalize(bearerToken);
        _model = string.IsNullOrWhiteSpace(model) ? QaDirectorHttpDefaults.DefaultModel : model.Trim();
        _tokenUsageCallback = tokenUsageCallback;
        _requestTimeout = requestTimeout ?? QaSupervisorHttpSettings.DefaultRequestTimeout;
        _maxResponseBytes = maxResponseBytes;
        if (httpClient is null)
        {
            _ownsHttp = true;
            _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
        }
        else
        {
            _http = httpClient;
        }
    }

    public async ValueTask<string?> RequestGoalJsonAsync(string compactUserJson, CancellationToken ct)
    {
        QaSupervisorArtifactGuard.ThrowIfForbiddenContent(compactUserJson);

        var body = new
        {
            model = _model,
            max_tokens = 384,
            response_format = new { type = "json_object" },
            messages = new[]
            {
                new
                {
                    role = "system",
                    content =
                        "You are a Lineage 2 Interlude QA bot director. Reply with a single JSON object only (no markdown). " +
                        "Allowed kinds: HuntGround or Merchant. " +
                        "Example: {\"kind\":\"HuntGround\",\"huntingGroundId\":\"ti_gremlins\",\"reason\":\"closest grounds row\"}. " +
                        "huntingGroundId MUST be copied from perception.grounds[].id for the bot's region; never invent ids. " +
                        "Merchant example: {\"kind\":\"Merchant\",\"npcTemplateId\":30001,\"buyListId\":1,\"buyItemId\":1835,\"reason\":\"resupply\"}."
                },
                new { role = "user", content = compactUserJson }
            }
        };

        string payload = JsonSerializer.Serialize(body, JsonOptions);
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _chatCompletionsEndpoint) { Content = content };
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);

        using var callTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        callTimeout.CancelAfter(_requestTimeout);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, callTimeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw CreateFailure("qa director call timed out.");
        }
        catch (Exception ex)
        {
            throw CreateFailure(ex.Message);
        }

        using (response)
        {
            if ((int)response.StatusCode is >= 300 and < 400)
                throw CreateFailure($"redirect status {(int)response.StatusCode} is not allowed.");

            byte[] responseBody;
            try
            {
                await using Stream stream = await response.Content.ReadAsStreamAsync(callTimeout.Token).ConfigureAwait(false);
                responseBody = await QaSupervisorBoundedStream.ReadAsync(stream, _maxResponseBytes, callTimeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw CreateFailure("qa director timed out while reading body.");
            }

            if (!response.IsSuccessStatusCode)
            {
                string detail = Encoding.UTF8.GetString(responseBody);
                throw CreateFailure($"HTTP status {(int)response.StatusCode}: {detail}");
            }

            return ParseAssistantContent(responseBody);
        }
    }

    string? ParseAssistantContent(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        if (root.TryGetProperty("usage", out JsonElement usage))
        {
            int prompt = usage.TryGetProperty("prompt_tokens", out JsonElement p) ? p.GetInt32() : 0;
            int completion = usage.TryGetProperty("completion_tokens", out JsonElement c) ? c.GetInt32() : 0;
            _tokenUsageCallback?.Invoke(prompt, completion);
        }

        if (root.TryGetProperty("choices", out JsonElement choices)
            && choices.GetArrayLength() > 0
            && choices[0].TryGetProperty("message", out JsonElement message)
            && message.TryGetProperty("content", out JsonElement contentElement))
        {
            return contentElement.GetString();
        }

        throw CreateFailure("chat completion missing assistant content.");
    }

    InvalidOperationException CreateFailure(string message) =>
        new(QaSupervisorHttpSecrets.SanitizeForLog(message, _bearerToken, _chatCompletionsEndpoint));

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }
}

public static class QaDirectorHttpDefaults
{
    public const string DefaultOpenRouterBaseUrl = "https://openrouter.ai/api/v1";
    public const string DefaultDeepSeekBaseUrl = "https://api.deepseek.com/v1";
    public const string DefaultModel = "deepseek/deepseek-v4.1-flash-1214";

    public static bool IsLoopback(Uri uri) =>
        uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || uri.Host == "127.0.0.1"
        || uri.Host == "::1";
}
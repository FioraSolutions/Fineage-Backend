using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Fineage.QaBots.Supervisor;

/// <summary>
/// OpenAI-compatible chat-completions supervisor (DeepSeek and other v1 providers).
/// </summary>
public sealed class OpenAiCompatibleHttpSupervisor : IAiSupervisor, IDisposable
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

    public OpenAiCompatibleHttpSupervisor(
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
        _model = string.IsNullOrWhiteSpace(model) ? "deepseek-chat" : model.Trim();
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

    public async ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(
        QaSupervisorAnomalyRequest request,
        CancellationToken ct)
    {
        string userPrompt = BuildUserPrompt(request);
        QaSupervisorArtifactGuard.ThrowIfForbiddenContent(userPrompt);

        var body = new
        {
            model = _model,
            response_format = new { type = "json_object" },
            messages = new[]
            {
                new
                {
                    role = "system",
                    content =
                        "You are a Lineage 2 QA supervisor. Reply with JSON only: " +
                        "{\"classification\":\"client_misconfig|inconclusive|likely_flake|server_bug\","
                        + "\"summary\":\"...\",\"reproHints\":[\"...\"]}"
                },
                new { role = "user", content = userPrompt }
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
            throw CreateFailure("openai-compatible supervisor call timed out.");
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
                throw CreateFailure("openai-compatible supervisor timed out while reading body.");
            }

            if (!response.IsSuccessStatusCode)
            {
                string detail = Encoding.UTF8.GetString(responseBody);
                throw CreateFailure($"HTTP status {(int)response.StatusCode}: {detail}");
            }

            return ParseChatCompletion(responseBody);
        }
    }

    static string BuildUserPrompt(QaSupervisorAnomalyRequest request)
    {
        var dto = new
        {
            request.Kind,
            request.RunId,
            request.Scenario,
            request.BotId,
            trigger = request.Trigger,
            request.StepId,
            request.Behavior,
            snapshot = request.Snapshot,
            highSignal = request.HighSignalEvents.Take(20),
            protocolTrace = request.ProtocolTrace.Take(40)
        };
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    QaSupervisorResponse ParseChatCompletion(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        if (root.TryGetProperty("usage", out JsonElement usage))
        {
            int prompt = usage.TryGetProperty("prompt_tokens", out JsonElement p) ? p.GetInt32() : 0;
            int completion = usage.TryGetProperty("completion_tokens", out JsonElement c) ? c.GetInt32() : 0;
            _tokenUsageCallback?.Invoke(prompt, completion);
        }

        string? assistantText = null;
        if (root.TryGetProperty("choices", out JsonElement choices)
            && choices.GetArrayLength() > 0
            && choices[0].TryGetProperty("message", out JsonElement message)
            && message.TryGetProperty("content", out JsonElement content))
        {
            assistantText = content.GetString();
        }

        if (string.IsNullOrWhiteSpace(assistantText))
            throw CreateFailure("chat completion missing assistant content.");

        QaSupervisorHttpResponseDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<QaSupervisorHttpResponseDto>(assistantText, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw CreateFailure(ex.Message);
        }

        string classification = QaSupervisorClassifications.NormalizeOrThrow(dto?.Classification);
        return new QaSupervisorResponse
        {
            Classification = classification,
            Summary = string.IsNullOrWhiteSpace(dto?.Summary) ? "openai-compatible supervisor" : dto.Summary.Trim(),
            ReproHints = dto?.ReproHints ?? [],
            Source = "http"
        };
    }

    InvalidOperationException CreateFailure(string message) =>
        new(QaSupervisorHttpSecrets.SanitizeForLog(message, _bearerToken, _chatCompletionsEndpoint));

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    sealed class QaSupervisorHttpResponseDto
    {
        public string? Classification { get; set; }
        public string? Summary { get; set; }
        public IReadOnlyList<string>? ReproHints { get; set; }
    }
}
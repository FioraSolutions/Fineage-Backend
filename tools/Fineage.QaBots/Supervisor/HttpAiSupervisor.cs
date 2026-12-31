using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Fineage.QaBots.Supervisor;

public sealed class HttpAiSupervisor : IAiSupervisor, IDisposable
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    readonly QaSupervisorHttpSettings _settings;
    readonly HttpClient _http;
    readonly bool _ownsHttp;

    public HttpAiSupervisor(QaSupervisorHttpSettings settings, HttpClient? httpClient = null)
    {
        _settings = settings;
        QaSupervisorBearerToken.ValidateAndNormalize(settings.BearerToken);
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
        ct.ThrowIfCancellationRequested();
        string payload = JsonSerializer.Serialize(request, JsonOptions);
        QaSupervisorArtifactGuard.ThrowIfForbiddenContent(payload);

        string bearer = QaSupervisorBearerToken.ValidateAndNormalize(_settings.BearerToken);
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _settings.Endpoint) { Content = content };
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        using var callTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        callTimeout.CancelAfter(_settings.RequestTimeout);
        CancellationToken callCt = callTimeout.Token;

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, callCt)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw CreateFailure("supervisor HTTP call timed out.");
        }
        catch (Exception ex)
        {
            throw CreateFailure(ex.Message);
        }

        using (response)
        {
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                throw CreateFailure(
                    $"supervisor HTTP redirect status {(int)response.StatusCode} is not allowed.");
            }

            byte[] body;
            try
            {
                await using Stream stream = await response.Content.ReadAsStreamAsync(callCt).ConfigureAwait(false);
                body = await QaSupervisorBoundedStream.ReadAsync(stream, _settings.MaxResponseBytes, callCt)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw CreateFailure("supervisor HTTP call timed out while reading body.");
            }
            catch (Exception ex)
            {
                throw CreateFailure(ex.Message);
            }

            if (!response.IsSuccessStatusCode)
            {
                string detail = Encoding.UTF8.GetString(body);
                throw CreateFailure($"supervisor HTTP status {(int)response.StatusCode}: {detail}");
            }

            QaSupervisorHttpResponseDto? dto;
            try
            {
                dto = JsonSerializer.Deserialize<QaSupervisorHttpResponseDto>(body, JsonOptions);
            }
            catch (JsonException ex)
            {
                throw CreateFailure(ex.Message);
            }

            string classification = QaSupervisorClassifications.NormalizeOrThrow(dto?.Classification);
            return new QaSupervisorResponse
            {
                Classification = classification,
                Summary = string.IsNullOrWhiteSpace(dto?.Summary) ? "http supervisor" : dto.Summary.Trim(),
                ReproHints = dto?.ReproHints ?? [],
                Source = "http"
            };
        }
    }

    InvalidOperationException CreateFailure(string message) =>
        new(QaSupervisorHttpSecrets.SanitizeForLog(message, _settings.BearerToken, _settings.Endpoint));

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
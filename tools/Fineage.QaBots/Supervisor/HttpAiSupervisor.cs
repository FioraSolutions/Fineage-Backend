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
        if (httpClient is null)
        {
            _ownsHttp = true;
            _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = settings.RequestTimeout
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
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _settings.Endpoint) { Content = content };
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.BearerToken);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new HttpRequestException(
                QaSupervisorHttpSecrets.SanitizeForLog(ex.Message, _settings.BearerToken, _settings.Endpoint),
                ex);
        }

        using (response)
        {
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                throw new InvalidOperationException(
                    $"supervisor HTTP redirect status {(int)response.StatusCode} is not allowed.");
            }

            byte[] body;
            try
            {
                await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                body = await QaSupervisorBoundedStream.ReadAsync(stream, _settings.MaxResponseBytes, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    QaSupervisorHttpSecrets.SanitizeForLog(ex.Message, _settings.BearerToken, _settings.Endpoint),
                    ex);
            }

            if (!response.IsSuccessStatusCode)
            {
                string detail = Encoding.UTF8.GetString(body);
                throw new InvalidOperationException(
                    QaSupervisorHttpSecrets.SanitizeForLog(
                        $"supervisor HTTP status {(int)response.StatusCode}: {detail}",
                        _settings.BearerToken,
                        _settings.Endpoint));
            }

            QaSupervisorHttpResponseDto? dto;
            try
            {
                dto = JsonSerializer.Deserialize<QaSupervisorHttpResponseDto>(body, JsonOptions);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException(
                    QaSupervisorHttpSecrets.SanitizeForLog(ex.Message, _settings.BearerToken, _settings.Endpoint),
                    ex);
            }

            if (dto is null || string.IsNullOrWhiteSpace(dto.Classification))
                throw new InvalidOperationException("supervisor HTTP response missing classification.");

            return new QaSupervisorResponse
            {
                Classification = dto.Classification.Trim(),
                Summary = string.IsNullOrWhiteSpace(dto.Summary) ? "http supervisor" : dto.Summary.Trim(),
                ReproHints = dto.ReproHints ?? [],
                Source = "http"
            };
        }
    }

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
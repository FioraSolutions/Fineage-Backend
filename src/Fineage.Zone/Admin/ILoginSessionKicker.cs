namespace Fineage.Zone.Admin;

public interface ILoginSessionKicker
{
    Task KickLoginSessionsAsync(IReadOnlyList<string> accounts, CancellationToken ct);
}

public sealed class NoopLoginSessionKicker : ILoginSessionKicker
{
    public static NoopLoginSessionKicker Instance { get; } = new();

    public Task KickLoginSessionsAsync(IReadOnlyList<string> accounts, CancellationToken ct) =>
        Task.CompletedTask;
}

public sealed class HttpLoginSessionKicker(HttpClient http, Uri endpoint, string adminToken) : ILoginSessionKicker
{
    public async Task KickLoginSessionsAsync(IReadOnlyList<string> accounts, CancellationToken ct)
    {
        if (accounts.Count == 0)
            return;
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", adminToken);
        request.Content = new StringContent(
            System.Text.Json.JsonSerializer.Serialize(new { accounts }),
            System.Text.Encoding.UTF8,
            "application/json");
        using HttpResponseMessage response = await http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }
}
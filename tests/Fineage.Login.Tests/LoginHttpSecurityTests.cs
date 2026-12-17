using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class LoginHttpSecurityTests
{
    [Fact]
    public async Task Chunked_body_over_8kb_without_content_length_is_rejected()
    {
        await using var host = await Start(LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]));
        var uri = new Uri(host.BaseUrl);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(uri.Host, uri.Port);
        await using NetworkStream stream = tcp.GetStream();
        string origin = uri.GetLeftPart(UriPartial.Authority);
        var sb = new StringBuilder();
        sb.Append("POST /api/auth/register HTTP/1.1\r\n");
        sb.Append("Host: ").Append(uri.Authority).Append("\r\n");
        sb.Append("Origin: ").Append(origin).Append("\r\n");
        sb.Append("Content-Type: application/json\r\n");
        sb.Append("Transfer-Encoding: chunked\r\n\r\n");
        string chunk = new string('a', 4096);
        sb.Append("1000\r\n").Append(chunk).Append("\r\n");
        sb.Append("1000\r\n").Append(chunk).Append("\r\n");
        sb.Append("010\r\n").Append(new string('b', 16)).Append("\r\n");
        sb.Append("0\r\n\r\n");
        byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
        await stream.WriteAsync(bytes);
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        string statusLine = await reader.ReadLineAsync() ?? "";
        Assert.StartsWith("HTTP/1.1 413", statusLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Taken_username_and_taken_email_responses_match()
    {
        await using var host = await Start(LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]));
        using var client = Client(host);

        var seed = await Post(client, "/api/auth/register", new
        {
            username = "taken_user",
            email = "taken@example.com",
            password = "password123"
        });
        Assert.Equal(HttpStatusCode.Created, seed.Status);

        AuthCall byUser = await Post(client, "/api/auth/register", new
        {
            username = "taken_user",
            email = "fresh1@example.com",
            password = "password123"
        });
        AuthCall byEmail = await Post(client, "/api/auth/register", new
        {
            username = "fresh2",
            email = "Taken@Example.com",
            password = "password123"
        });

        Assert.Equal(byUser.Status, byEmail.Status);
        Assert.Equal(byUser.Body.ToString(), byEmail.Body.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, byUser.Status);
        Assert.Equal(LoginHttpHost.RegistrationRejectedCode, byUser.Body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Registration_limits_apply_per_ip_and_per_subnet()
    {
        await using var host = await Start(LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["http://127.0.0.1"]));
        using var client = Client(host);

        for (int i = 0; i < LoginHttpRegistrationLimits.MaxRegistrationsPerIp; i++)
        {
            var call = await Post(client, "/api/auth/register", new
            {
                username = $"ip_user_{i}",
                email = $"ip{i}@example.com",
                password = "password123"
            }, forwardedFor: "203.0.113.10");
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall limitedIp = await Post(client, "/api/auth/register", new
        {
            username = "ip_user_blocked",
            email = "blocked@example.com",
            password = "password123"
        }, forwardedFor: "203.0.113.10");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedIp.Status);
        Assert.Equal("rate_limited", limitedIp.Body.GetProperty("error").GetString());

        for (int i = 0; i < LoginHttpRegistrationLimits.MaxRegistrationsPerSubnet; i++)
        {
            var call = await Post(client, "/api/auth/register", new
            {
                username = $"subnet_user_{i}",
                email = $"subnet{i}@example.com",
                password = "password123"
            }, forwardedFor: $"10.0.0.{i + 1}");
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall limitedSubnet = await Post(client, "/api/auth/register", new
        {
            username = "subnet_blocked",
            email = "subnetblocked@example.com",
            password = "password123"
        }, forwardedFor: "10.0.0.99");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedSubnet.Status);
    }

    [Fact]
    public async Task X_forwarded_for_from_untrusted_peer_does_not_bypass_ip_limit()
    {
        await using var host = await Start(LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]));
        using var client = Client(host);

        for (int i = 0; i < LoginHttpRegistrationLimits.MaxRegistrationsPerIp; i++)
        {
            var call = await Post(client, "/api/auth/register", new
            {
                username = $"xff_ignore_{i}",
                email = $"xff{i}@example.com",
                password = "password123"
            }, forwardedFor: $"198.51.100.{i + 1}");
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall blocked = await Post(client, "/api/auth/register", new
        {
            username = "xff_ignore_blocked",
            email = "xffblocked@example.com",
            password = "password123"
        }, forwardedFor: "198.51.100.250");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.Status);
    }

    [Fact]
    public async Task X_forwarded_for_from_trusted_proxy_is_used_for_ip_limit()
    {
        await using var host = await Start(LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["http://127.0.0.1"]));
        using var client = Client(host);
        const string clientIp = "203.0.113.44";

        for (int i = 0; i < LoginHttpRegistrationLimits.MaxRegistrationsPerIp; i++)
        {
            var call = await Post(client, "/api/auth/register", new
            {
                username = $"trusted_{i}",
                email = $"trusted{i}@example.com",
                password = "password123"
            }, forwardedFor: clientIp);
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall blocked = await Post(client, "/api/auth/register", new
        {
            username = "trusted_blocked",
            email = "trustedblocked@example.com",
            password = "password123"
        }, forwardedFor: clientIp);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.Status);

        AuthCall otherIp = await Post(client, "/api/auth/register", new
        {
            username = "trusted_other_ip",
            email = "trustedother@example.com",
            password = "password123"
        }, forwardedFor: "203.0.113.45");
        Assert.Equal(HttpStatusCode.Created, otherIp.Status);
    }

    [Fact]
    public async Task Mutating_request_with_disallowed_origin_is_rejected()
    {
        await using var host = await Start(LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]));
        using var client = Client(host, origin: "https://evil.example");

        AuthCall call = await Post(client, "/api/auth/register", new
        {
            username = "origin_block",
            email = "origin@example.com",
            password = "password123"
        });
        Assert.Equal(HttpStatusCode.Forbidden, call.Status);
        Assert.Equal("origin_not_allowed", call.Body.GetProperty("error").GetString());
    }

    static Task<LoginHttpHost> Start(LoginHttpSecuritySettings security) =>
        LoginHttpHost.StartAsync(
            new LoginService(
                MemoryAccountStore.InMemory(),
                new ZoneTicketStore(MemoryAccountStore.InMemory(), ZoneIdentity.Resolve()),
                WorldStatePunishments.Gate(MemoryAccountStore.InMemory())),
            IPAddress.Loopback,
            0,
            security,
            TimeProvider.System);

    static HttpClient Client(LoginHttpHost host, string? origin = null)
    {
        var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl + "/") };
        string value = origin ?? new Uri(host.BaseUrl).GetLeftPart(UriPartial.Authority);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", value);
        return client;
    }

    static async Task<AuthCall> Post(HttpClient client, string path, object body, string? forwardedFor = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        if (forwardedFor != null)
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        using HttpResponseMessage response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        return new AuthCall(response.StatusCode, doc.RootElement.Clone());
    }

    sealed record AuthCall(HttpStatusCode Status, JsonElement Body);
}
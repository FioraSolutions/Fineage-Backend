using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Testing;
using Xunit;

using Fineage.Net.Host;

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
            password = "securepass123"
        });
        Assert.Equal(HttpStatusCode.Created, seed.Status);

        AuthCall byUser = await Post(client, "/api/auth/register", new
        {
            username = "taken_user",
            email = "fresh1@example.com",
            password = "securepass123"
        });
        AuthCall byEmail = await Post(client, "/api/auth/register", new
        {
            username = "fresh2",
            email = "Taken@Example.com",
            password = "securepass123"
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
                password = "securepass123"
            }, forwardedFor: "203.0.113.10");
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall limitedIp = await Post(client, "/api/auth/register", new
        {
            username = "ip_user_blocked",
            email = "blocked@example.com",
            password = "securepass123"
        }, forwardedFor: "203.0.113.10");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedIp.Status);
        Assert.Equal("rate_limited", limitedIp.Body.GetProperty("error").GetString());

        for (int i = 0; i < LoginHttpRegistrationLimits.MaxRegistrationsPerSubnet; i++)
        {
            var call = await Post(client, "/api/auth/register", new
            {
                username = $"subnet_user_{i}",
                email = $"subnet{i}@example.com",
                password = "securepass123"
            }, forwardedFor: $"10.0.0.{i + 1}");
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall limitedSubnet = await Post(client, "/api/auth/register", new
        {
            username = "subnet_blocked",
            email = "subnetblocked@example.com",
            password = "securepass123"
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
                password = "securepass123"
            }, forwardedFor: $"198.51.100.{i + 1}");
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall blocked = await Post(client, "/api/auth/register", new
        {
            username = "xff_ignore_blocked",
            email = "xffblocked@example.com",
            password = "securepass123"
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
                password = "securepass123"
            }, forwardedFor: clientIp);
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall blocked = await Post(client, "/api/auth/register", new
        {
            username = "trusted_blocked",
            email = "trustedblocked@example.com",
            password = "securepass123"
        }, forwardedFor: clientIp);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.Status);

        AuthCall otherIp = await Post(client, "/api/auth/register", new
        {
            username = "trusted_other_ip",
            email = "trustedother@example.com",
            password = "securepass123"
        }, forwardedFor: "203.0.113.45");
        Assert.Equal(HttpStatusCode.Created, otherIp.Status);
    }

    [Fact]
    public async Task Percent_encoded_register_path_still_requires_allowed_origin()
    {
        await using var host = await Start(LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]));
        using var evil = Client(host, origin: "https://evil.example");
        AuthCall blocked = await Post(evil, "/api/auth/%72egister", new
        {
            username = "enc_evil",
            email = "enc_evil@example.com",
            password = "securepass123"
        });
        Assert.Equal(HttpStatusCode.Forbidden, blocked.Status);

        using var good = Client(host);
        AuthCall ok = await Post(good, "/api/auth/%72egister", new
        {
            username = "enc_ok",
            email = "enc_ok@example.com",
            password = "securepass123"
        });
        Assert.Equal(HttpStatusCode.Created, ok.Status);
    }

    [Fact]
    public async Task Trailing_slash_path_still_requires_allowed_origin()
    {
        await using var host = await Start(LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]));
        using var evil = Client(host, origin: "https://evil.example");
        AuthCall blocked = await Post(evil, "/api/auth/register/", new
        {
            username = "slash_evil",
            email = "slash_evil@example.com",
            password = "securepass123"
        });
        Assert.Equal(HttpStatusCode.Forbidden, blocked.Status);

        using var good = Client(host);
        AuthCall ok = await Post(good, "/api/auth/register/", new
        {
            username = "slash_ok",
            email = "slash_ok@example.com",
            password = "securepass123"
        });
        Assert.Equal(HttpStatusCode.Created, ok.Status);
    }

    [Fact]
    public async Task Missing_or_null_origin_on_register_is_rejected()
    {
        await using var host = await Start(LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]));
        using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl + "/") };

        using var noOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = new StringContent("""{"username":"no_origin","email":"no@example.com","password":"securepass123"}""", Encoding.UTF8, "application/json")
        };
        using HttpResponseMessage missing = await client.SendAsync(noOrigin);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);

        using var nullOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = new StringContent("""{"username":"null_origin","email":"null@example.com","password":"securepass123"}""", Encoding.UTF8, "application/json")
        };
        nullOrigin.Headers.TryAddWithoutValidation("Origin", "null");
        using HttpResponseMessage literalNull = await client.SendAsync(nullOrigin);
        Assert.Equal(HttpStatusCode.Forbidden, literalNull.StatusCode);
    }

    [Fact]
    public async Task Options_preflight_returns_cors_headers_for_allowed_origin_only()
    {
        await using var host = await Start(LoginHttpSecuritySettings.DirectLoopbackHttp(["http://127.0.0.1"]));
        string allowed = new Uri(host.BaseUrl).GetLeftPart(UriPartial.Authority);
        using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl + "/") };

        using var ok = new HttpRequestMessage(HttpMethod.Options, "/api/auth/register");
        ok.Headers.TryAddWithoutValidation("Origin", allowed);
        ok.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        ok.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "content-type");
        using HttpResponseMessage allowedResponse = await client.SendAsync(ok);
        Assert.Equal(HttpStatusCode.NoContent, allowedResponse.StatusCode);
        Assert.Equal(allowed, allowedResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("GET, POST, OPTIONS", allowedResponse.Headers.GetValues("Access-Control-Allow-Methods").Single());
        Assert.Equal("Content-Type", allowedResponse.Headers.GetValues("Access-Control-Allow-Headers").Single());
        Assert.Contains("Origin", allowedResponse.Headers.GetValues("Vary").Single(), StringComparison.OrdinalIgnoreCase);

        using var bad = new HttpRequestMessage(HttpMethod.Options, "/api/auth/register");
        bad.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        using HttpResponseMessage denied = await client.SendAsync(bad);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Two_hop_forwarded_for_chain_uses_client_ip_for_registration_limit()
    {
        await using var host = await Start(LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["http://127.0.0.1"]));
        using var client = Client(host);
        const string clientIp = "203.0.113.88";
        string chain = $"{clientIp}, 10.0.0.5";

        for (int i = 0; i < LoginHttpRegistrationLimits.MaxRegistrationsPerIp; i++)
        {
            AuthCall call = await Post(client, "/api/auth/register", new
            {
                username = $"chain_{i}",
                email = $"chain{i}@example.com",
                password = "securepass123"
            }, forwardedFor: chain);
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall blocked = await Post(client, "/api/auth/register", new
        {
            username = "chain_blocked",
            email = "chainblocked@example.com",
            password = "securepass123"
        }, forwardedFor: chain);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.Status);
    }

    [Fact]
    public async Task Ipv6_subnet_registration_limit_applies_under_forwarded_headers()
    {
        await using var host = await Start(LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["http://127.0.0.1"]));
        using var client = Client(host);

        for (int i = 0; i < LoginHttpRegistrationLimits.MaxRegistrationsPerSubnet; i++)
        {
            string addr = $"2001:db8:1234::{i + 1:X}";
            AuthCall call = await Post(client, "/api/auth/register", new
            {
                username = $"v6subnet_{i}",
                email = $"v6subnet{i}@example.com",
                password = "securepass123"
            }, forwardedFor: addr);
            Assert.Equal(HttpStatusCode.Created, call.Status);
        }

        AuthCall blocked = await Post(client, "/api/auth/register", new
        {
            username = "v6subnet_blocked",
            email = "v6blocked@example.com",
            password = "securepass123"
        }, forwardedFor: "2001:db8:1234::ab");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.Status);
    }

    [Fact]
    public void Allowed_origin_config_rejects_invalid_authorities()
    {
        Assert.Throws<ArgumentException>(() => LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["null"]));
        Assert.Throws<ArgumentException>(() => LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["https://*/*.evil"]));
        Assert.Throws<ArgumentException>(() => LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["https://evil.example/landing"]));
        Assert.Throws<ArgumentException>(() => LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["https://evil.example?x=1"]));
        Assert.Throws<ArgumentException>(() => LoginHttpSecuritySettings.LoopbackTrustsForwardedHeaders(["https://evil.example/"]));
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
            password = "securepass123"
        });
        Assert.Equal(HttpStatusCode.Forbidden, call.Status);
        Assert.Equal("origin_not_allowed", call.Body.GetProperty("error").GetString());
    }

    [Fact]
    public void ResolveForListen_uses_loopback_defaults_in_development_when_http_env_is_unset()
    {
        string? prevEnv = Environment.GetEnvironmentVariable("FINEAGE_ENV");
        string? prevOrigins = Environment.GetEnvironmentVariable(LoginHttpSecuritySettings.AllowedOriginsVariable);
        try
        {
            Environment.SetEnvironmentVariable("FINEAGE_ENV", "development");
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.AllowedOriginsVariable, null);

            var settings = LoginHttpSecuritySettings.ResolveForListen(52699);
            Assert.Contains("http://127.0.0.1:52699", settings.AllowedOrigins);
            Assert.Contains("http://localhost:52699", settings.AllowedOrigins);
            Assert.False(settings.TerminatesTls);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_ENV", prevEnv);
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.AllowedOriginsVariable, prevOrigins);
        }
    }

    [Fact]
    public void ResolveForListen_uses_fineage_world_defaults_in_production_when_http_env_is_unset()
    {
        string? prevEnv = Environment.GetEnvironmentVariable("FINEAGE_ENV");
        string? prevOrigins = Environment.GetEnvironmentVariable(LoginHttpSecuritySettings.AllowedOriginsVariable);
        string? prevProxies = Environment.GetEnvironmentVariable(LoginHttpSecuritySettings.TrustedProxiesVariable);
        try
        {
            Environment.SetEnvironmentVariable("FINEAGE_ENV", "production");
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.AllowedOriginsVariable, null);
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.TrustedProxiesVariable, "127.0.0.0/8");

            var settings = LoginHttpSecuritySettings.ResolveForListen(5080);
            Assert.Contains("https://fineage.world", settings.AllowedOrigins);
            Assert.Contains("https://fineage.evpoint.by", settings.AllowedOrigins);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_ENV", prevEnv);
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.AllowedOriginsVariable, prevOrigins);
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.TrustedProxiesVariable, prevProxies);
        }
    }

    [Fact]
    public void FromEnvironment_merges_legacy_transition_origins_in_production()
    {
        string? prevEnv = Environment.GetEnvironmentVariable("FINEAGE_ENV");
        string? prevOrigins = Environment.GetEnvironmentVariable(LoginHttpSecuritySettings.AllowedOriginsVariable);
        string? prevProxies = Environment.GetEnvironmentVariable(LoginHttpSecuritySettings.TrustedProxiesVariable);
        try
        {
            Environment.SetEnvironmentVariable("FINEAGE_ENV", "production");
            Environment.SetEnvironmentVariable(
                LoginHttpSecuritySettings.AllowedOriginsVariable,
                "https://fineage.world");
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.TrustedProxiesVariable, "127.0.0.0/8");

            var settings = LoginHttpSecuritySettings.FromEnvironment();
            Assert.Contains("https://api.fineage.evpoint.by", settings.AllowedOrigins);
            Assert.Contains("https://fineage.evpoint.by", settings.AllowedOrigins);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_ENV", prevEnv);
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.AllowedOriginsVariable, prevOrigins);
            Environment.SetEnvironmentVariable(LoginHttpSecuritySettings.TrustedProxiesVariable, prevProxies);
        }
    }

    static Task<LoginHttpHost> Start(LoginHttpSecuritySettings security) =>
        LoginHttpHost.StartAsync(
            new LoginService(
                MemoryAccountStore.InMemory(),
                new ZoneTicketStore(MemoryAccountStore.InMemory(), ZoneIdentity.Resolve()),
                WorldStatePunishments.Gate(MemoryAccountStore.InMemory()),
                LoginServiceDependencies.Create(TimeProvider.System)),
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
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Fineage.Accounts;
using Fineage.Protocol.Health;

namespace Fineage.Login;

public sealed record AuthOkBody(bool Ok, string Username, string Mode);

public sealed record AuthErrBody(bool Ok, string Error);

/// <summary>
/// Play-landing status. <paramref name="Ok"/> is Login readiness (#989: every <c>/health/ready</c> check passes —
/// database reachable and migrated); <paramref name="Login"/> is true when this process answers.
/// <paramref name="Zone"/> is Zone reachability. <paramref name="PlayersOnline"/> is the live count, or 0 when Zone is down.
/// <paramref name="Database"/> is the database check alone.
/// </summary>
public sealed record StatusBody(bool Ok, bool Login, bool Zone, int PlayersOnline, bool Database);

/// <summary>Kestrel surface for the play-landing auth contract. Same <see cref="LoginService"/> as TCP login.</summary>
public sealed class LoginHttpHost : IAsyncDisposable
{
    static readonly JsonSerializerOptions StatusJson = new(JsonSerializerDefaults.Web);

    readonly WebApplication _app;
    readonly IZoneStatusSource _zoneStatus;

    LoginHttpHost(WebApplication app, string baseUrl, IZoneStatusSource zoneStatus, string? zoneStatusProbe)
    {
        _app = app;
        _zoneStatus = zoneStatus;
        BaseUrl = baseUrl;
        ZoneStatusProbe = zoneStatusProbe;
    }

    public string BaseUrl { get; }

    /// <summary>Absolute zone status URL, or null when the probe is disabled.</summary>
    public string? ZoneStatusProbe { get; }

    public static async Task<LoginHttpHost> StartAsync(
        LoginService service,
        IPAddress address,
        int port,
        CancellationToken ct = default,
        IZoneStatusSource? zoneStatus = null,
        HealthBoard? health = null)
    {
        // #989: without a board the host still answers liveness; readiness then only says the process is up.
        var board = health ?? new HealthBoard();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = "Fineage.Login"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(Url(address, port));
        var app = builder.Build();
        IZoneStatusSource source = zoneStatus ?? (IZoneStatusSource?)HttpZoneStatusSource.FromEnvironment() ?? UnavailableZoneStatus.Instance;
        string? probeUrl = source is HttpZoneStatusSource http ? http.Url.AbsoluteUri : null;
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            await next().ConfigureAwait(false);
        });
        app.MapGet("/api/status", async (HttpContext http, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            ZoneStatusReading reading;
            try
            {
                reading = await source.ReadAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                reading = ZoneStatusReading.Down;
            }

            int players = reading.Reachable ? Math.Max(0, reading.PlayersOnline) : 0;
            var ready = board.Readiness();
            bool database = ready.Checks.Where(check => check.Name == "database").All(check => check.Ok);
            return Results.Json(new StatusBody(ready.Ok, true, reading.Reachable, players, database), StatusJson);
        });
        app.MapGet("/health/live", () => Report(board.Liveness()));
        app.MapGet("/health/ready", () => Report(board.Readiness()));
        app.MapPost("/api/auth/register", async (HttpRequest request, CancellationToken token) =>
            await HandleRegisterAsync(request, token, service).ConfigureAwait(false));
        app.MapPost("/api/auth/login", async (HttpRequest request, CancellationToken token) =>
            await HandleLoginAsync(request, token, service).ConfigureAwait(false));

        try
        {
            await app.StartAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            if (source is IDisposable disposable)
                disposable.Dispose();
            throw;
        }

        string bound = app.Urls.FirstOrDefault()
            ?? app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault()
            ?? throw new InvalidOperationException("HTTP listener did not bind.");
        return new LoginHttpHost(app, bound.TrimEnd('/'), source, probeUrl);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
        if (_zoneStatus is IDisposable disposable)
            disposable.Dispose();
    }

    static string Url(IPAddress address, int port)
    {
        string host = address.Equals(IPAddress.IPv6Any) ? "[::]"
            : address.Equals(IPAddress.Any) ? "0.0.0.0"
            : address.ToString();
        return $"http://{host}:{port}";
    }

    static async Task<IResult> HandleRegisterAsync(HttpRequest request, CancellationToken ct, LoginService service)
    {
        JsonDocument? doc = await ReadObjectAsync(request, ct).ConfigureAwait(false);
        if (doc == null)
            return Err(400, "invalid_body");

        using (doc)
        {
            string? username = Field(doc.RootElement, "username");
            string? email = Field(doc.RootElement, "email");
            string? password = Field(doc.RootElement, "password");
            LoginResult<string> result = service.RegisterLanding(username, email, password);
            return From(result, successStatus: 201);
        }
    }

    static async Task<IResult> HandleLoginAsync(HttpRequest request, CancellationToken ct, LoginService service)
    {
        JsonDocument? doc = await ReadObjectAsync(request, ct).ConfigureAwait(false);
        if (doc == null)
            return Err(400, "invalid_body");

        using (doc)
        {
            string? username = Field(doc.RootElement, "username");
            string? password = Field(doc.RootElement, "password");
            LoginResult<string> result = await service
                .LoginLandingAsync(username, password, HttpPeer(request), ct)
                .ConfigureAwait(false);
            return From(result, successStatus: 200);
        }
    }

    static async Task<JsonDocument?> ReadObjectAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength is > 8192)
            return null;
        try
        {
            var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return null;
            }

            return doc;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static string? Field(JsonElement obj, string name)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (!prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            return prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : null;
        }

        return null;
    }

    static IResult From(LoginResult<string> result, int successStatus)
    {
        if (result.Ok && result.Value != null)
            return Results.Json(new AuthOkBody(true, result.Value, LandingAuth.Mode), statusCode: successStatus);
        int status = result.Code switch
        {
            "username_taken" or "email_taken" => 409,
            "invalid_credentials" => 401,
            "rate_limited" or "server_busy" => 429,
            _ => 400
        };
        string code = string.IsNullOrEmpty(result.Code) ? "invalid_body" : result.Code;
        return Results.Json(new AuthErrBody(false, code), statusCode: status);
    }

    static IResult Report(HealthReport report) =>
        Results.Text(report.ToJson(), "application/json; charset=utf-8", statusCode: report.StatusCode);

    static IResult Err(int status, string code) =>
        Results.Json(new AuthErrBody(false, code), statusCode: status);

    static IPEndPoint HttpPeer(HttpRequest request)
    {
        IPAddress? address = request.HttpContext.Connection.RemoteIpAddress;
        if (address == null)
            throw new InvalidOperationException("login_http_remote_ip_missing");
        return new IPEndPoint(address, 0);
    }
}

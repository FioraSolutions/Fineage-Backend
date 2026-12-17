using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Fineage.Accounts;
using Fineage.Net.Host;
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
    internal const string RegistrationRejectedCode = "registration_rejected";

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
        LoginHttpSecuritySettings security,
        TimeProvider time,
        CancellationToken ct = default,
        IZoneStatusSource? zoneStatus = null,
        HealthBoard? health = null)
    {
        ArgumentNullException.ThrowIfNull(security);
        ArgumentNullException.ThrowIfNull(time);

        HealthBoard board;
        if (health != null)
            board = health;
        else
            board = new HealthBoard();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = "Fineage.Login"
        });
        builder.Logging.ClearProviders();

        builder.WebHost.ConfigureKestrel(serverOptions =>
        {
            serverOptions.Limits.MaxRequestBodySize = LoginHttpRegistrationLimits.MaxBodyBytes;
            serverOptions.Listen(address, port, listenOptions =>
            {
                if (security.TerminatesTls)
                {
                    listenOptions.UseHttps(
                        security.TlsCertificatePath!,
                        security.TlsCertificateKeyPath!);
                }
            });
        });

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (System.Net.IPNetwork network in security.TrustedProxyNetworks)
                options.KnownIPNetworks.Add(network);
        });
        builder.Services.AddSingleton(time);
        builder.Services.AddSingleton(new BoundedKeyedLimiter(LoginHttpRegistrationLimits.KeyStoreCapacity));
        var securityState = new LoginHttpSecurityState(security);
        builder.Services.AddSingleton(securityState);

        var app = builder.Build();
        IZoneStatusSource source;
        if (zoneStatus != null)
        {
            source = zoneStatus;
        }
        else
        {
            HttpZoneStatusSource? envProbe = HttpZoneStatusSource.FromEnvironment();
            if (envProbe != null)
                source = envProbe;
            else
                source = UnavailableZoneStatus.Instance;
        }

        string? probeUrl = source is HttpZoneStatusSource httpSource ? httpSource.Url.AbsoluteUri : null;

        if (security.TrustedProxyNetworks.Count > 0)
            app.UseForwardedHeaders();

        TimeProvider clock = app.Services.GetRequiredService<TimeProvider>();
        BoundedKeyedLimiter registrationLimiter = app.Services.GetRequiredService<BoundedKeyedLimiter>();

        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            await next().ConfigureAwait(false);
        });

        app.Use(async (ctx, next) =>
        {
            if (IsMutatingAuthEndpoint(ctx.Request))
            {
                string? origin = ctx.Request.Headers.Origin;
                if (!securityState.Current.IsOriginAllowed(origin))
                {
                    await WriteJsonAsync(ctx, StatusCodes.Status403Forbidden, new AuthErrBody(false, "origin_not_allowed"))
                        .ConfigureAwait(false);
                    return;
                }

                if (origin != null)
                    ctx.Response.Headers.AccessControlAllowOrigin = origin;
                ctx.Response.Headers.Vary = "Origin";
            }

            if (HttpMethods.IsOptions(ctx.Request.Method)
                && IsMutatingAuthEndpointPath(ctx.Request.Path))
            {
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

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
        app.MapPost("/api/auth/register", (HttpRequest request, HttpContext http, CancellationToken token) =>
            HandleRegisterAsync(
                request,
                http,
                registrationLimiter,
                clock,
                token,
                (user, email, password) => service.RegisterLanding(user, email, password)));
        app.MapPost("/api/auth/login", (HttpRequest request, CancellationToken token) =>
            HandleAsync(request, token, (user, _, password) => service.LoginLanding(user, password), successStatus: 200));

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
        bound = bound.TrimEnd('/');
        securityState.Bind(new Uri(bound + "/"));
        return new LoginHttpHost(app, bound, source, probeUrl);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
        if (_zoneStatus is IDisposable disposable)
            disposable.Dispose();
    }

    static bool TryAllowRegistration(HttpContext http, BoundedKeyedLimiter limiter, TimeProvider time)
    {
        if (!TcpPeerKeys.TryGetLimiterKeys(http.Connection.RemoteIpAddress, out string ipKey, out string subnetKey))
            return false;

        var rules = new BoundedKeyedLimiter.WindowLimit[2];
        rules[0] = new BoundedKeyedLimiter.WindowLimit($"reg:ip:{ipKey}", LoginHttpRegistrationLimits.MaxRegistrationsPerIp);
        rules[1] = new BoundedKeyedLimiter.WindowLimit($"reg:subnet:{subnetKey}", LoginHttpRegistrationLimits.MaxRegistrationsPerSubnet);
        return limiter.TryConsumeAll(time, rules, LoginHttpRegistrationLimits.Window);
    }

    static bool IsMutatingAuthEndpoint(HttpRequest request) =>
        IsMutatingAuthEndpointPath(request.Path)
        && (HttpMethods.IsPost(request.Method) || HttpMethods.IsOptions(request.Method));

    static bool IsMutatingAuthEndpointPath(PathString path) =>
        path.Equals("/api/auth/register", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase);

    static async Task<IResult> HandleRegisterAsync(
        HttpRequest request,
        HttpContext http,
        BoundedKeyedLimiter registrationLimiter,
        TimeProvider clock,
        CancellationToken ct,
        Func<string?, string?, string?, LoginResult<string>> call)
    {
        BodyRead read = await ReadObjectAsync(request, ct).ConfigureAwait(false);
        if (read.TooLarge)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (read.Document == null)
            return Err(400, "invalid_body");

        using (read.Document)
        {
            string? username = Field(read.Document.RootElement, "username");
            string? email = Field(read.Document.RootElement, "email");
            string? password = Field(read.Document.RootElement, "password");
            if (LandingAuth.ValidateUsername(username, out string user) is { } userError)
                return Err(400, userError);
            if (LandingAuth.ValidateEmail(email, out string mail) is { } mailError)
                return Err(400, mailError);
            if (LandingAuth.RegisterPasswordError(password, user, mail) is { } passwordError)
                return Err(400, passwordError);
            if (!TryAllowRegistration(http, registrationLimiter, clock))
                return RateLimited();
            return FromRegister(call(username, email, password));
        }
    }

    static async Task<IResult> HandleAsync(
        HttpRequest request,
        CancellationToken ct,
        Func<string?, string?, string?, LoginResult<string>> call,
        int successStatus)
    {
        BodyRead read = await ReadObjectAsync(request, ct).ConfigureAwait(false);
        if (read.TooLarge)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (read.Document == null)
            return Err(400, "invalid_body");

        using (read.Document)
        {
            string? username = Field(read.Document.RootElement, "username");
            string? email = Field(read.Document.RootElement, "email");
            string? password = Field(read.Document.RootElement, "password");
            return From(call(username, email, password), successStatus);
        }
    }

    static async Task<BodyRead> ReadObjectAsync(HttpRequest request, CancellationToken ct)
    {
        IHttpMaxRequestBodySizeFeature? limitFeature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limitFeature != null)
            limitFeature.MaxRequestBodySize = LoginHttpRegistrationLimits.MaxBodyBytes;

        if (request.ContentLength is > LoginHttpRegistrationLimits.MaxBodyBytes)
            return BodyRead.TooLargeBody();

        try
        {
            await using Stream body = new MaxBytesRequestBody(request.Body, LoginHttpRegistrationLimits.MaxBodyBytes);
            var doc = await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return BodyRead.Invalid();
            }

            return BodyRead.Ok(doc);
        }
        catch (MaxBytesRequestBody.BodyTooLargeException)
        {
            return BodyRead.TooLargeBody();
        }
        catch (JsonException)
        {
            return BodyRead.Invalid();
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

    static IResult FromRegister(LoginResult<string> result)
    {
        if (result.Ok && result.Value != null)
            return Results.Json(new AuthOkBody(true, result.Value, LandingAuth.Mode), statusCode: StatusCodes.Status201Created);
        if (result.Code is "username_taken" or "email_taken")
            return RegistrationRejected();
        return From(result, successStatus: StatusCodes.Status201Created);
    }

    static IResult From(LoginResult<string> result, int successStatus)
    {
        if (result.Ok && result.Value != null)
            return Results.Json(new AuthOkBody(true, result.Value, LandingAuth.Mode), statusCode: successStatus);
        int status = result.Code switch
        {
            "invalid_credentials" => StatusCodes.Status401Unauthorized,
            "rate_limited" => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status400BadRequest
        };
        string code = string.IsNullOrEmpty(result.Code) ? "invalid_body" : result.Code;
        return Results.Json(new AuthErrBody(false, code), statusCode: status);
    }

    static IResult Report(HealthReport report) =>
        Results.Text(report.ToJson(), "application/json; charset=utf-8", statusCode: report.StatusCode);

    static IResult Err(int status, string code) =>
        Results.Json(new AuthErrBody(false, code), statusCode: status);

    static IResult RegistrationRejected() =>
        Results.Json(new AuthErrBody(false, RegistrationRejectedCode), statusCode: StatusCodes.Status400BadRequest);

    static IResult RateLimited() =>
        Results.Json(new AuthErrBody(false, "rate_limited"), statusCode: StatusCodes.Status429TooManyRequests);

    static Task WriteJsonAsync(HttpContext ctx, int status, AuthErrBody body) =>
        Results.Json(body, statusCode: status).ExecuteAsync(ctx);

    readonly struct BodyRead(JsonDocument? document, bool tooLarge)
    {
        public JsonDocument? Document { get; } = document;
        public bool TooLarge { get; } = tooLarge;

        public static BodyRead Ok(JsonDocument doc) => new(doc, false);
        public static BodyRead Invalid() => new(null, false);
        public static BodyRead TooLargeBody() => new(null, true);
    }

    sealed class LoginHttpSecurityState(LoginHttpSecuritySettings initial)
    {
        LoginHttpSecuritySettings _current = initial;
        public LoginHttpSecuritySettings Current => _current;

        public void Bind(Uri publicBaseUrl) => _current = _current.WithBoundPublicOrigin(publicBaseUrl);
    }

    sealed class MaxBytesRequestBody(Stream inner, int maxBytes) : Stream
    {
        int _total;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return 0;
            _total += read;
            if (_total > maxBytes)
                throw new BodyTooLargeException();
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            if (read == 0)
                return 0;
            _total += read;
            if (_total > maxBytes)
                throw new BodyTooLargeException();
            return read;
        }

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        internal sealed class BodyTooLargeException : Exception;
    }
}
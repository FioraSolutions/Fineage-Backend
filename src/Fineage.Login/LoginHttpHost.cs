using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Net.Host;
using Fineage.Login.Cabinet;
using Fineage.Login.Net;
using Fineage.Game.Admin;
using Fineage.Protocol.Health;
using Fineage.Login.Verification;
using Fineage.Game;
namespace Fineage.Login;

public sealed record AuthOkBody(
    bool Ok,
    string Username,
    string Mode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DeviceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DeviceToken = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExpiresAtUtc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TokenScope = null);

public sealed record AuthErrBody(bool Ok, string Error);

/// <summary>
/// Play-landing status. <paramref name="Ok"/> is Login readiness (#989: every <c>/health/ready</c> check passes —
/// database reachable and migrated); <paramref name="Login"/> is true when this process answers.
/// <paramref name="Zone"/> is Zone reachability. <paramref name="PlayersOnline"/> is the live count, or 0 when Zone is down.
/// <paramref name="Database"/> is the database check alone.
/// </summary>
public sealed record StatusBody(bool Ok, bool Login, bool Zone, int PlayersOnline, bool Database);

/// <summary>Public hostname defaults for the landing Worker, launcher, and client bootstrap.</summary>
public sealed record PublicEndpointsBody(
    string WebsiteOrigin,
    string ApiOrigin,
    string DownloadBaseUrl,
    string AccountPageUrl,
    string LoginNetHost,
    string GameNetHost,
    string CookieDomain,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CookieDomainLegacy);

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
        HealthBoard? health = null,
        LoginAccountSessionHub? loginSessions = null,
        LoginHttpVerification? accountVerification = null)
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
            if (security.TrustedProxyNetworks.Count > 0)
                options.ForwardLimit = security.ForwardedForLimit;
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
            ctx.Response.Headers.CacheControl = "private, no-store";
            await next().ConfigureAwait(false);
        });

        app.Use(NormalizeLandingAuthPathMiddleware());
        app.UseRouting();
        app.Use(LandingOriginMiddleware(securityState));

        app.MapGet("/api/public/endpoints", () =>
        {
            return Results.Json(
                new PublicEndpointsBody(
                    FineagePublicEndpoints.WebsiteOrigin,
                    FineagePublicEndpoints.ApiOrigin,
                    FineagePublicEndpoints.DownloadBaseUrl,
                    FineagePublicEndpoints.AccountPageUrl,
                    FineagePublicEndpoints.PrimaryLoginNetHost,
                    FineagePublicEndpoints.ResolveGameNetAdvertiseHost(),
                    FineagePublicEndpoints.PrimaryCookieDomain,
                    FineagePublicEndpoints.LegacyCookieDomain),
                StatusJson);
        });

        app.MapGet("/api/status", async (HttpContext http, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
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

        MapMutatingAuthRegister(app, "/api/auth/register", registrationLimiter, clock, service);
        MapMutatingAuthRegister(app, "/api/auth/login", registrationLimiter, clock, service, login: true);
        MapMutatingAuthPost(app, "/api/auth/device/revoke", login: true, registrationLimiter, clock, service,
            (request, http, token) => HandleRevokeDeviceAsync(request, http, token, service));
        MapMutatingAuthOptions(app, "/api/auth/device/revoke");
        MapMutatingAuthPost(app, "/api/auth/device/revoke-all", login: true, registrationLimiter, clock, service,
            (request, http, token) => HandleRevokeAllDevicesAsync(request, http, token, service));
        MapMutatingAuthOptions(app, "/api/auth/device/revoke-all");

        MapWebAuthPost(app, "/api/auth/web/logout", service,
            (http, token) => HandleWebLogoutAsync(http, token, service));
        MapWebAuthOptions(app, "/api/auth/web/logout");

        MapWebAuthGet(app, "/api/cabinet/characters", service,
            (http, token) => HandleCabinetCharactersAsync(http, token, service));
        MapWebAuthOptions(app, "/api/cabinet/characters");
        MapWebAuthGet(app, "/api/cabinet/characters/{characterId:int}/inventory", service,
            (http, token, characterId) => HandleCabinetInventoryAsync(http, token, service, characterId));
        MapWebAuthOptions(app, "/api/cabinet/characters/{characterId:int}/inventory");

        MapAdminAntibotLoginKick(app, loginSessions);

        LoginHttpVerification? verification = accountVerification
            ?? LoginHttpVerification.TryFromEnvironment(service.Store, service.AccountBans, clock);
        MapAccountVerification(app, service, verification);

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

    static void MapMutatingAuthRegister(
        WebApplication app,
        string path,
        BoundedKeyedLimiter registrationLimiter,
        TimeProvider clock,
        LoginService service,
        bool login = false)
    {
        MapMutatingAuthPost(app, path, login, registrationLimiter, clock, service);
        MapMutatingAuthOptions(app, path);
    }

    delegate Task<IResult> MutatingAuthHandler(HttpRequest request, HttpContext http, CancellationToken token);

    static void MapMutatingAuthPost(
        WebApplication app,
        string path,
        bool login,
        BoundedKeyedLimiter registrationLimiter,
        TimeProvider clock,
        LoginService service,
        MutatingAuthHandler? handler = null)
    {
        if (login)
        {
            MutatingAuthHandler dispatch = handler ?? ((request, http, token) => HandleLoginAsync(request, http, token, service));
            app.MapPost(path, (HttpRequest request, HttpContext http, CancellationToken token) =>
                    dispatch(request, http, token))
                .WithMetadata(new LandingMutatingAuthEndpoint());
            return;
        }

        app.MapPost(path, (HttpRequest request, HttpContext http, CancellationToken token) =>
                HandleRegisterAsync(
                    request,
                    http,
                    registrationLimiter,
                    clock,
                    token,
                    service.RegisterLanding))
            .WithMetadata(new LandingMutatingAuthEndpoint());
    }

    static void MapMutatingAuthOptions(WebApplication app, string path) =>
        app.MapMethods(path, [HttpMethods.Options], () => Results.StatusCode(StatusCodes.Status204NoContent))
            .WithMetadata(new LandingMutatingAuthEndpoint());

    static void MapWebAuthPost(
        WebApplication app,
        string path,
        LoginService service,
        Func<HttpContext, CancellationToken, Task<IResult>> handler)
    {
        app.MapPost(path, (HttpContext http, CancellationToken token) => handler(http, token))
            .WithMetadata(new LandingWebAuthEndpoint());
    }

    static void MapWebAuthOptions(WebApplication app, string path) =>
        app.MapMethods(path, [HttpMethods.Options], () => Results.StatusCode(StatusCodes.Status204NoContent))
            .WithMetadata(new LandingWebAuthEndpoint());

    static void MapWebAuthGet(
        WebApplication app,
        string path,
        LoginService service,
        Func<HttpContext, CancellationToken, Task<IResult>> handler)
    {
        app.MapGet(path, (HttpContext http, CancellationToken token) => handler(http, token))
            .WithMetadata(new LandingWebAuthEndpoint());
    }

    static void MapWebAuthGet(
        WebApplication app,
        string path,
        LoginService service,
        Func<HttpContext, CancellationToken, int, Task<IResult>> handler)
    {
        app.MapGet(path, (HttpContext http, CancellationToken token, int characterId) => handler(http, token, characterId))
            .WithMetadata(new LandingWebAuthEndpoint());
    }

    static void MapAccountVerification(WebApplication app, LoginService service, LoginHttpVerification? verification)
    {
        app.MapGet("/api/account/verification/status", (HttpContext http, CancellationToken token) =>
                HandleVerificationStatus(http, token, service))
            .WithMetadata(new LandingWebAuthEndpoint());

        app.MapMethods(
            "/api/account/verification/status",
            [HttpMethods.Options],
            () => Results.StatusCode(StatusCodes.Status204NoContent))
            .WithMetadata(new LandingWebAuthEndpoint());

        app.MapPost("/api/account/verification/start", (HttpContext http, CancellationToken token) =>
                HandleVerificationStart(http, token, service, verification))
            .WithMetadata(new LandingWebAuthEndpoint());

        app.MapMethods(
            "/api/account/verification/start",
            [HttpMethods.Options],
            () => Results.StatusCode(StatusCodes.Status204NoContent))
            .WithMetadata(new LandingWebAuthEndpoint());

        if (verification?.WebhookEnabled == true)
        {
            string configuredSecret = verification.WebhookSecret!;
            TelegramVerificationHandler handler = verification.Webhook!;
            app.MapPost("/api/webhooks/telegram/verify", async (HttpContext http, CancellationToken token) =>
            {
                if (!TelegramWebhookSecretAuth.TryValidate(
                        http.Request.Headers["X-Telegram-Bot-Api-Secret-Token"],
                        configuredSecret,
                        out _))
                    return Results.StatusCode(StatusCodes.Status401Unauthorized);

                System.Text.Json.JsonDocument? doc;
                try
                {
                    doc = await System.Text.Json.JsonDocument.ParseAsync(http.Request.Body, cancellationToken: token)
                        .ConfigureAwait(false);
                }
                catch (System.Text.Json.JsonException)
                {
                    return Results.StatusCode(StatusCodes.Status400BadRequest);
                }

                using (doc)
                {
                    _ = await handler.HandleUpdateAsync(doc.RootElement, token).ConfigureAwait(false);
                    return Results.Ok();
                }
            });
        }
    }

    static Task<IResult> HandleVerificationStatus(HttpContext http, CancellationToken ct, LoginService service)
    {
        ct.ThrowIfCancellationRequested();
        ReadCabinetHeaders(http, out string? authorization, out string? deviceId, out string? claimedAccount);
        LoginResult<AccountVerificationPublicStatus> result = service.VerificationStatus(authorization, deviceId, claimedAccount);
        return Task.FromResult(FromVerification(result));
    }

    static Task<IResult> HandleVerificationStart(
        HttpContext http,
        CancellationToken ct,
        LoginService service,
        LoginHttpVerification? verification)
    {
        ct.ThrowIfCancellationRequested();
        if (verification == null || !verification.PlayerApiEnabled)
        {
            return Task.FromResult(Results.Json(
                new AuthErrBody(false, "verification_disabled"),
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }

        ReadCabinetHeaders(http, out string? authorization, out string? deviceId, out string? claimedAccount);
        LoginResult<AccountVerificationPublicStatus> result = service.VerificationStart(
            authorization,
            deviceId,
            claimedAccount,
            verification);
        return Task.FromResult(FromVerification(result));
    }

    static IResult FromVerification(LoginResult<AccountVerificationPublicStatus> result)
    {
        if (result.Ok && result.Value != null)
            return Results.Json(result.Value, statusCode: StatusCodes.Status200OK);
        if (string.Equals(result.Code, "account_banned", StringComparison.Ordinal))
            return Results.Json(new AuthErrBody(false, "account_banned"), statusCode: StatusCodes.Status403Forbidden);
        if (string.Equals(result.Code, "verification_disabled", StringComparison.Ordinal))
            return Results.Json(new AuthErrBody(false, "verification_disabled"), statusCode: StatusCodes.Status503ServiceUnavailable);
        if (string.Equals(result.Code, "rate_limited", StringComparison.Ordinal))
            return Results.Json(new AuthErrBody(false, "rate_limited"), statusCode: StatusCodes.Status429TooManyRequests);
        return Results.Json(
            new AuthErrBody(false, DeviceTokenValidator.UnauthorizedErrorCode),
            statusCode: StatusCodes.Status401Unauthorized);
    }

    static void MapAdminAntibotLoginKick(WebApplication app, LoginAccountSessionHub? loginSessions)
    {
        if (loginSessions == null)
            return;
        string? token = AdminHttpBearerAuth.ReadConfiguredToken();
        app.MapPost("/api/admin/antibot/disconnect-login-sessions", async (HttpContext http, CancellationToken ct) =>
        {
            if (!AdminHttpBearerAuth.TryValidate(http.Request.Headers.Authorization, token, out _))
                return Results.Json(new { ok = false, error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
            LoginKickBody? body;
            try
            {
                body = await http.Request.ReadFromJsonAsync<LoginKickBody>(cancellationToken: ct).ConfigureAwait(false);
            }
            catch
            {
                body = null;
            }

            if (body?.Accounts == null || body.Accounts.Count == 0)
                return Results.Json(new { ok = false, error = "invalid_body" }, statusCode: StatusCodes.Status400BadRequest);
            int kicked = loginSessions.DisconnectAccounts(body.Accounts);
            return Results.Json(new { ok = true, kicked });
        });
    }

    sealed record LoginKickBody(IReadOnlyList<string> Accounts);

    static Func<RequestDelegate, RequestDelegate> NormalizeLandingAuthPathMiddleware() =>
        next => async http =>
        {
            string? raw = http.Request.Path.Value;
            if (raw != null && raw.Length > 1 && raw.EndsWith('/'))
            {
                string trimmed = raw.TrimEnd('/');
                if (IsLandingAuthCanonicalPath(trimmed))
                    http.Request.Path = trimmed;
            }

            await next(http).ConfigureAwait(false);
        };

    static bool IsLandingAuthCanonicalPath(string path) =>
        path.Equals("/api/auth/register", StringComparison.Ordinal)
        || path.Equals("/api/auth/login", StringComparison.Ordinal)
        || path.Equals("/api/auth/device/revoke", StringComparison.Ordinal)
        || path.Equals("/api/auth/device/revoke-all", StringComparison.Ordinal)
        || path.Equals("/api/auth/web/logout", StringComparison.Ordinal)
        || path.Equals("/api/cabinet/characters", StringComparison.Ordinal)
        || path.StartsWith("/api/cabinet/characters/", StringComparison.Ordinal)
        || path.Equals("/api/account/verification/start", StringComparison.Ordinal)
        || path.Equals("/api/account/verification/status", StringComparison.Ordinal);

    static Func<RequestDelegate, RequestDelegate> LandingOriginMiddleware(LoginHttpSecurityState securityState) =>
        next => async http =>
        {
            Endpoint? endpoint = http.GetEndpoint();
            bool mutating = endpoint?.Metadata.GetMetadata<LandingMutatingAuthEndpoint>() is not null;
            bool webAuth = endpoint?.Metadata.GetMetadata<LandingWebAuthEndpoint>() is not null;
            if (!mutating && !webAuth)
            {
                await next(http).ConfigureAwait(false);
                return;
            }

            string? origin = http.Request.Headers.Origin;
            bool allowed = securityState.Current.IsOriginAllowed(origin);

            if (HttpMethods.IsOptions(http.Request.Method))
            {
                if (!allowed)
                {
                    await WriteJsonAsync(http, StatusCodes.Status403Forbidden, new AuthErrBody(false, "origin_not_allowed"))
                        .ConfigureAwait(false);
                    return;
                }

                WriteCorsHeaders(http, origin);
                http.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            if (!allowed)
            {
                await WriteJsonAsync(http, StatusCodes.Status403Forbidden, new AuthErrBody(false, "origin_not_allowed"))
                    .ConfigureAwait(false);
                return;
            }

            WriteCorsHeaders(http, origin);
            await next(http).ConfigureAwait(false);
        };

    static void WriteCorsHeaders(HttpContext ctx, string? origin)
    {
        if (origin != null)
            ctx.Response.Headers.AccessControlAllowOrigin = origin;
        ctx.Response.Headers.AccessControlAllowMethods = "GET, POST, OPTIONS";
        ctx.Response.Headers.AccessControlAllowHeaders = "Content-Type";
        ctx.Response.Headers.Vary = "Origin";
    }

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
            {
                LogIngressRateLimited(http, "registration");
                return RateLimited();
            }

            LoginResult<string> registered = call(username, email, password);
            LogLandingAuth(http, user, registered);
            return FromRegister(registered);
        }
    }

    static async Task<IResult> HandleLoginAsync(
        HttpRequest request,
        HttpContext http,
        CancellationToken ct,
        LoginService service)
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
            string? deviceId = Field(read.Document.RootElement, "deviceId");
            string? deviceName = Field(read.Document.RootElement, "deviceName");
            string? deviceToken = Field(read.Document.RootElement, "deviceToken");
            string? scopeRaw = Field(read.Document.RootElement, "scope");
            if (DeviceTokenScopeRules.ParseRequestedScope(scopeRaw, out DeviceTokenScope deviceScope) is { } scopeError)
                return Err(400, scopeError);
            EndPoint remote = ClientEndPoint(http) ?? throw new InvalidOperationException("login_http_remote_ip_missing");

            LoginResult<HttpLoginSuccess> result;
            if (!string.IsNullOrWhiteSpace(deviceToken))
            {
                if (deviceScope == DeviceTokenScope.Web)
                    return Err(400, "invalid_scope");
                result = await service
                    .LoginLandingDeviceTokenAsync(username ?? email, deviceId, deviceToken, remote, ct)
                    .ConfigureAwait(false);
            }
            else
            {
                result = await service
                    .LoginLandingPasswordAsync(
                        username ?? email,
                        password,
                        deviceId,
                        deviceName,
                        deviceScope,
                        remote,
                        ct)
                    .ConfigureAwait(false);
            }

            LogLandingAuth(http, username ?? email, result);
            return FromHttpLogin(result, successStatus: StatusCodes.Status200OK);
        }
    }

    static async Task<IResult> HandleRevokeDeviceAsync(
        HttpRequest request,
        HttpContext http,
        CancellationToken ct,
        LoginService service)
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
            string? deviceId = Field(read.Document.RootElement, "deviceId");
            EndPoint remote = ClientEndPoint(http) ?? throw new InvalidOperationException("login_http_remote_ip_missing");
            LoginResult<int> result = service.RevokeDeviceTokenLanding(username ?? email, password, deviceId, remote);
            if (result.Ok)
                return Results.Json(new { ok = true }, statusCode: StatusCodes.Status200OK);
            return FromRevoke(result);
        }
    }

    static async Task<IResult> HandleRevokeAllDevicesAsync(
        HttpRequest request,
        HttpContext http,
        CancellationToken ct,
        LoginService service)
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
            EndPoint remote = ClientEndPoint(http) ?? throw new InvalidOperationException("login_http_remote_ip_missing");
            LoginResult<int> result = service.RevokeAllDeviceTokensLanding(username ?? email, password, remote);
            if (result.Ok)
                return Results.Json(new { ok = true, revoked = result.Value }, statusCode: StatusCodes.Status200OK);
            return FromRevoke(result);
        }
    }

    static Task<IResult> HandleWebLogoutAsync(HttpContext http, CancellationToken ct, LoginService service)
    {
        ct.ThrowIfCancellationRequested();
        string? authorization = http.Request.Headers.Authorization;
        string? deviceId = http.Request.Headers["X-Fineage-Device-Id"];
        string? claimedAccount = http.Request.Headers["X-Fineage-Account"];
        LoginResult<bool> result = service.WebLogout(authorization, deviceId, claimedAccount);
        return Task.FromResult(FromWebLogout(result));
    }

    static Task<IResult> HandleCabinetCharactersAsync(HttpContext http, CancellationToken ct, LoginService service)
    {
        ct.ThrowIfCancellationRequested();
        ReadCabinetHeaders(http, out string? authorization, out string? deviceId, out string? claimedAccount);
        LoginResult<CabinetCharactersResponse> result = service.CabinetListCharacters(authorization, deviceId, claimedAccount);
        return Task.FromResult(FromCabinet(result));
    }

    static Task<IResult> HandleCabinetInventoryAsync(
        HttpContext http,
        CancellationToken ct,
        LoginService service,
        int characterId)
    {
        ct.ThrowIfCancellationRequested();
        ReadCabinetHeaders(http, out string? authorization, out string? deviceId, out string? claimedAccount);
        LoginResult<CabinetInventoryResponse> result = service.CabinetGetInventory(
            authorization,
            deviceId,
            claimedAccount,
            characterId);
        return Task.FromResult(FromCabinet(result));
    }

    static void ReadCabinetHeaders(
        HttpContext http,
        out string? authorization,
        out string? deviceId,
        out string? claimedAccount)
    {
        authorization = http.Request.Headers.Authorization;
        deviceId = http.Request.Headers["X-Fineage-Device-Id"];
        claimedAccount = http.Request.Headers["X-Fineage-Account"];
    }

    static IResult FromCabinet<T>(LoginResult<T> result)
    {
        if (result.Ok && result.Value != null)
            return Results.Json(result.Value, statusCode: StatusCodes.Status200OK);
        if (string.Equals(result.Code, "account_banned", StringComparison.Ordinal))
            return Results.Json(new AuthErrBody(false, "account_banned"), statusCode: StatusCodes.Status403Forbidden);
        if (string.Equals(result.Code, "not_found", StringComparison.Ordinal))
            return Results.Json(new AuthErrBody(false, "not_found"), statusCode: StatusCodes.Status404NotFound);
        if (string.Equals(result.Code, "rate_limited", StringComparison.Ordinal))
            return Results.Json(new AuthErrBody(false, "rate_limited"), statusCode: StatusCodes.Status429TooManyRequests);
        return Results.Json(
            new AuthErrBody(false, DeviceTokenValidator.UnauthorizedErrorCode),
            statusCode: StatusCodes.Status401Unauthorized);
    }

    static void LogLandingAuth(HttpContext http, string? identifier, LoginResult<HttpLoginSuccess> result)
    {
        EndPoint? client = ClientEndPoint(http);
        if (result.Ok && result.Value != null)
        {
            SecurityEventLog.Write(
                SecurityEvent.AuthSuccess(SecurityEventSurfaces.LoginHttp, client, result.Value.Username));
            return;
        }

        if (string.Equals(result.Code, "rate_limited", StringComparison.Ordinal))
        {
            SecurityEventLog.Write(
                SecurityEvent.AuthRefused(SecurityEventSurfaces.LoginHttp, client, identifier, result.Code));
            return;
        }

        SecurityEventLog.Write(
            SecurityEvent.AuthFailure(SecurityEventSurfaces.LoginHttp, client, identifier, result.Code));
    }

    static void LogLandingAuth(HttpContext http, string? identifier, LoginResult<string> result)
    {
        EndPoint? client = ClientEndPoint(http);
        if (result.Ok && result.Value != null)
        {
            SecurityEventLog.Write(
                SecurityEvent.AuthSuccess(SecurityEventSurfaces.LoginHttp, client, result.Value));
            return;
        }

        if (string.Equals(result.Code, "rate_limited", StringComparison.Ordinal))
        {
            SecurityEventLog.Write(
                SecurityEvent.AuthRefused(SecurityEventSurfaces.LoginHttp, client, identifier, result.Code));
            return;
        }

        SecurityEventLog.Write(
            SecurityEvent.AuthFailure(SecurityEventSurfaces.LoginHttp, client, identifier, result.Code));
    }

    static void LogIngressRateLimited(HttpContext http, string limiter)
    {
        EndPoint? client = ClientEndPoint(http);
        SecurityEventLog.Write(
            SecurityEvent.IngressRateLimited(SecurityEventSurfaces.LoginHttp, client, limiter, "rate_limited"));
    }

    static EndPoint? ClientEndPoint(HttpContext http)
    {
        IPAddress? address = http.Connection.RemoteIpAddress;
        return address == null ? null : new IPEndPoint(address, 0);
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
        return FromFailure(result.Code);
    }

    static IResult FromHttpLogin(LoginResult<HttpLoginSuccess> result, int successStatus)
    {
        if (result.Ok && result.Value != null)
        {
            DeviceTokenGrant? remember = result.Value.RememberDevice;
            string? scope = remember == null
                ? null
                : DeviceTokenScopeRules.ToStorageValue(result.Value.TokenScope);
            return Results.Json(
                new AuthOkBody(
                    true,
                    result.Value.Username,
                    LandingAuth.Mode,
                    remember?.DeviceId,
                    remember?.Token,
                    remember?.ExpiresAtUtc.ToString("O"),
                    scope),
                statusCode: successStatus);
        }

        return FromFailure(result.Code);
    }

    static IResult FromWebLogout(LoginResult<bool> result)
    {
        if (result.Ok)
            return Results.Json(new { ok = true }, statusCode: StatusCodes.Status200OK);
        return Results.Json(
            new AuthErrBody(false, DeviceTokenValidator.UnauthorizedErrorCode),
            statusCode: StatusCodes.Status401Unauthorized);
    }

    static IResult FromRevoke(LoginResult<int> result) => FromFailure(result.Code);

    static IResult FromFailure(string? code)
    {
        int status = code switch
        {
            "invalid_credentials" => StatusCodes.Status401Unauthorized,
            "rate_limited" or "server_busy" => StatusCodes.Status429TooManyRequests,
            "username_taken" or "email_taken" => StatusCodes.Status409Conflict,
            "device_token_expired" => StatusCodes.Status401Unauthorized,
            "device_not_found" => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status400BadRequest
        };
        string error = string.IsNullOrEmpty(code) ? "invalid_body" : code;
        return Results.Json(new AuthErrBody(false, error), statusCode: status);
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
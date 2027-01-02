using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fineage.Game.AntiBot;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Fineage.Zone.World;

namespace Fineage.Zone.Admin;

public sealed class ZoneAdminHttpHost : IAsyncDisposable
{
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    readonly WebApplication _app;

    ZoneAdminHttpHost(WebApplication app, string baseUrl)
    {
        _app = app;
        BaseUrl = baseUrl;
    }

    public string BaseUrl { get; }

    public static async Task<ZoneAdminHttpHost?> TryStartAsync(
        ZoneWorld world,
        ZoneAdminHttpAuth auth,
        ILoginSessionKicker loginKicker,
        IPAddress address,
        int port,
        CancellationToken ct = default)
    {
        if (!auth.Enabled)
            return null;
        if (port < 0)
            return null;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = "Fineage.Zone.AdminHttp",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(address, port));
        builder.Services.AddSingleton(world);
        builder.Services.AddSingleton(auth);
        builder.Services.AddSingleton(loginKicker);

        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            await next(context).ConfigureAwait(false);
        });

        app.MapGet(AdminAntibotUi.PagePath, () => Results.Content(AdminAntibotUi.Html, "text/html; charset=utf-8"));

        app.MapGet("/api/admin/antibot/flagged", async (
            HttpContext http,
            ZoneWorld zone,
            ZoneAdminHttpAuth gate,
            int? minScore,
            int? limit,
            string? search,
            CancellationToken token) =>
        {
            if (!gate.TryAuthorize(http.Request, out int code, out string error))
                return Results.Json(new { ok = false, error }, statusCode: code);

            IReadOnlyList<AntiBotFlaggedRow> rows = await zone
                .QueryAntiBotFlaggedAsync(minScore ?? 40, limit ?? 100, search, token)
                .ConfigureAwait(false);
            return Results.Json(new { ok = true, items = rows }, JsonOptions);
        });

        app.MapPost("/api/admin/antibot/{accountId}/freeze-economy", async (
            HttpContext http,
            string accountId,
            ZoneWorld zone,
            ZoneAdminHttpAuth gate,
            CancellationToken token) =>
        {
            if (!gate.TryAuthorize(http.Request, out int code, out string error))
                return Results.Json(new { ok = false, error }, statusCode: code);
            FreezeBody? body = await ReadJsonAsync<FreezeBody>(http.Request, token).ConfigureAwait(false);
            if (body == null)
                return Results.Json(new { ok = false, error = "invalid_body" }, statusCode: StatusCodes.Status400BadRequest);
            bool updated = await zone.SetAccountEconomyFrozenAsync(accountId, body.Frozen, token).ConfigureAwait(false);
            return updated
                ? Results.Json(new { ok = true, frozen = body.Frozen })
                : Results.Json(new { ok = false, error = "not_found" }, statusCode: StatusCodes.Status404NotFound);
        });

        app.MapPost("/api/admin/antibot/{accountId}/challenge", async (
            HttpContext http,
            string accountId,
            ZoneWorld zone,
            ZoneAdminHttpAuth gate,
            CancellationToken token) =>
        {
            if (!gate.TryAuthorize(http.Request, out int code, out string error))
                return Results.Json(new { ok = false, error }, statusCode: code);
            bool updated = await zone.ChallengeAccountReverifyAsync(accountId, token).ConfigureAwait(false);
            return updated
                ? Results.Json(new { ok = true })
                : Results.Json(new { ok = false, error = "not_found" }, statusCode: StatusCodes.Status404NotFound);
        });

        app.MapPost("/api/admin/antibot/{accountId}/ban-cascade", async (
            HttpContext http,
            string accountId,
            ZoneWorld zone,
            ZoneAdminHttpAuth gate,
            ILoginSessionKicker loginKicker,
            CancellationToken token) =>
        {
            if (!gate.TryAuthorize(http.Request, out int code, out string error))
                return Results.Json(new { ok = false, error }, statusCode: code);
            IReadOnlyList<string> banned = await zone
                .BanCascadeLinkedAccountsAsync(accountId, token)
                .ConfigureAwait(false);
            if (banned.Count == 0)
                return Results.Json(new { ok = false, error = "not_found" }, statusCode: StatusCodes.Status404NotFound);
            await loginKicker.KickLoginSessionsAsync(banned, token).ConfigureAwait(false);
            return Results.Json(new { ok = true, bannedAccounts = banned }, JsonOptions);
        });

        try
        {
            await app.StartAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            Console.Error.WriteLine($"[ZONE] admin HTTP bind failed: {ex.Message}");
            await app.DisposeAsync().ConfigureAwait(false);
            return null;
        }

        string? bound = app.Urls.FirstOrDefault()
            ?? app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(bound))
            throw new InvalidOperationException("admin HTTP listener did not bind");
        return new ZoneAdminHttpHost(app, bound.TrimEnd('/'));
    }

    static async Task<T?> ReadJsonAsync<T>(HttpRequest request, CancellationToken ct)
    {
        try
        {
            return await request.ReadFromJsonAsync<T>(JsonOptions, ct).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync().ConfigureAwait(false);

    sealed record FreezeBody(bool Frozen);
}
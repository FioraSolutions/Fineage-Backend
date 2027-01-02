using System.Text.Json;
using Fineage.QaBots.Panel;
using Fineage.QaBots.Panel.Host;
using Microsoft.AspNetCore.Mvc;

string bind = ResolveBind(args);
string? panelToken = Environment.GetEnvironmentVariable(QaPanelAuth.PanelTokenEnvironmentVariable);
QaPanelAuth.ValidateStartupBind(bind, panelToken);
bool loopbackAuthDisabled = QaPanelAuth.IsLoopbackAuthDisabled(bind, panelToken);
if (string.IsNullOrWhiteSpace(panelToken) && !loopbackAuthDisabled)
{
    throw new InvalidOperationException(
        $"{QaPanelAuth.PanelTokenEnvironmentVariable} must be set for the QA panel (fail closed), or bind loopback with {QaPanelAuth.DisableAuthEnvironmentVariable}=1.");
}
panelToken ??= "";

var secretsPath = QaPanelSecretsStore.ResolveDefaultPath();
var secrets = new QaPanelSecretsStore(secretsPath);
var hourly = new QaPanelHourlyBudget();
var supervisorRuntime = new QaPanelSupervisorRuntime(secrets, hourly);
var directorRuntime = new QaPanelDirectorRuntime(secrets);
var feed = new QaPanelEventFeed();
var orchestratorConfig = QaOrchestratorConfig.Load(secrets);
await using var orchestrator = new QaBotOrchestrator(orchestratorConfig, supervisorRuntime, directorRuntime, feed);

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};
AppDomain.CurrentDomain.ProcessExit += (_, _) => cts.Cancel();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args });
builder.WebHost.UseUrls($"http://{bind}");
var app = builder.Build();

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        if (string.IsNullOrEmpty(panelToken) && !loopbackAuthDisabled)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsync("panel token not configured").ConfigureAwait(false);
            return;
        }

        string? auth = context.Request.Headers.Authorization;
        if (string.IsNullOrEmpty(auth)
            && context.Request.Query.TryGetValue("token", out var queryToken)
            && queryToken.Count > 0)
        {
            auth = $"Bearer {queryToken[0]}";
        }

        if (!QaPanelAuth.TryValidateBearer(auth, panelToken, out string failure, loopbackAuthDisabled))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync(failure).ConfigureAwait(false);
            return;
        }
    }

    await next().ConfigureAwait(false);
});

app.MapGet("/", () => Results.Content(QaPanelUi.BuildHtml(loopbackAuthDisabled), "text/html"));

app.MapGet("/api/summary", () =>
{
    return Results.Json(new
    {
        summary = orchestrator.BuildSummary(),
        supervisor = supervisorRuntime.Settings,
        director = directorRuntime.Settings,
        emergencyStop = orchestrator.EmergencyStopEngaged
    });
});

app.MapGet("/api/bots", () =>
{
    var bots = orchestrator.Workers.Select(w => ToBotDto(w.Snapshot)).ToList();
    return Results.Json(new { bots });
});

app.MapGet("/api/bots/{id:int}", (int id) =>
{
    QaBotWorker? worker = orchestrator.Workers.FirstOrDefault(w => w.BotId == id);
    if (worker is null)
        return Results.NotFound();
    return Results.Json(ToBotDto(worker.Snapshot, includeDetail: true));
});

app.MapPost("/api/bots/{id:int}/start", async (int id) =>
{
    if (!orchestrator.TryStartBot(id, out string? error))
    {
        if (string.Equals(error, "not_found", StringComparison.Ordinal))
            return Results.NotFound();
        if (string.Equals(error, "emergency_stop_engaged", StringComparison.Ordinal))
            return Results.Conflict(new { error });
        return Results.BadRequest(new { error });
    }

    await Task.CompletedTask;
    return Results.Ok();
});

app.MapPost("/api/bots/{id:int}/stop", async (int id) =>
{
    QaBotWorker? worker = orchestrator.Workers.FirstOrDefault(w => w.BotId == id);
    if (worker is null)
        return Results.NotFound();
    await worker.StopAsync();
    return Results.Ok();
});

app.MapPost("/api/bots/{id:int}/restart", async (int id) =>
{
    (bool ok, string? error) = await orchestrator.TryRestartBotAsync(id);
    if (!ok)
    {
        if (string.Equals(error, "not_found", StringComparison.Ordinal))
            return Results.NotFound();
        if (string.Equals(error, "emergency_stop_engaged", StringComparison.Ordinal))
            return Results.Conflict(new { error });
        return Results.BadRequest(new { error });
    }

    return Results.Ok();
});

app.MapGet("/api/supervisor/settings", () => Results.Json(supervisorRuntime.Settings));

app.MapPut("/api/supervisor/settings", ([FromBody] QaPanelSupervisorSettingsDto dto) =>
{
    supervisorRuntime.UpdateSettings(dto.ToSettings());
    return Results.Ok(new { applied = true, supervisor = supervisorRuntime.Settings });
});

app.MapGet("/api/director/settings", () => Results.Json(directorRuntime.Settings));

app.MapPut("/api/director/settings", ([FromBody] QaPanelDirectorSettingsDto dto) =>
{
    try
    {
        directorRuntime.UpdateSettings(dto.ToSettings());
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
    catch (UriFormatException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }

    return Results.Ok(new { applied = true, director = directorRuntime.Settings });
});

app.MapPost("/api/orchestrator/emergency-stop", async () =>
{
    await orchestrator.EngageEmergencyStopAsync();
    return Results.Ok(new { emergencyStop = orchestrator.EmergencyStopEngaged });
});

app.MapPost("/api/orchestrator/emergency-stop/reset", ([FromBody] EmergencyStopResetDto body) =>
{
    if (body.Confirm != true)
        return Results.BadRequest(new { error = "confirm:true required" });
    orchestrator.ResetEmergencyStop();
    return Results.Ok(new { emergencyStop = orchestrator.EmergencyStopEngaged });
});

app.MapGet("/api/secrets", () =>
{
    QaPanelSecretsSnapshot snap = secrets.Read();
    return Results.Json(new
    {
        configured = snap.ApiKeyConfigured,
        hint = snap.ApiKeyHint,
        bots = snap.Bots,
        accountMode = orchestratorConfig.AccountMode.ToString()
    });
});

app.MapPut("/api/secrets/api-key", ([FromBody] ApiKeyDto body) =>
{
    if (string.IsNullOrWhiteSpace(body.ApiKey))
        return Results.BadRequest(new { error = "apiKey required" });
    secrets.WriteApiKey(body.ApiKey);
    supervisorRuntime.NotifySecretsChanged();
    directorRuntime.NotifySecretsChanged();
    var snap = secrets.Read();
    return Results.Json(new { configured = true, hint = snap.ApiKeyHint });
});

app.MapDelete("/api/secrets/api-key", () =>
{
    secrets.ClearApiKey();
    supervisorRuntime.NotifySecretsChanged();
    directorRuntime.NotifySecretsChanged();
    return Results.Json(new { configured = false, hint = (string?)null });
});

app.MapPut("/api/secrets/director-api-key", ([FromBody] DirectorApiKeyDto body) =>
{
    if (string.IsNullOrWhiteSpace(body.ApiKey))
        return Results.BadRequest(new { error = "apiKey required" });
    if (string.IsNullOrWhiteSpace(body.ProviderBaseUrl))
        return Results.BadRequest(new { error = "providerBaseUrl required" });
    try
    {
        secrets.WriteDirectorApiKey(body.ProviderBaseUrl, body.ApiKey);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
    catch (UriFormatException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }

    directorRuntime.NotifySecretsChanged();
    string host = QaPanelSecretsStore.NormalizeProviderHost(body.ProviderBaseUrl);
    string? hint = secrets.ReadDirectorApiKey(body.ProviderBaseUrl);
    return Results.Json(new
    {
        configured = true,
        host,
        hint = hint is null ? null : QaPanelSecretsStore.MaskApiKey(hint),
    });
});

app.MapDelete("/api/secrets/director-api-key", ([FromBody] DirectorApiKeyClearDto? body) =>
{
    if (body?.ProviderBaseUrl is not null)
        secrets.ClearDirectorApiKey(body.ProviderBaseUrl);
    else
        secrets.ClearDirectorApiKey();
    directorRuntime.NotifySecretsChanged();
    return Results.Json(new { configured = false });
});

app.MapGet("/api/feed/decisions", () => Results.Json(new { items = feed.RecentDecisions() }));
app.MapGet("/api/feed/life-reviews", () => Results.Json(new { items = feed.RecentLifeReviews() }));

app.MapNavigationHotspotApi(orchestrator.NavigationHotspots);

app.MapPost("/api/orchestrator/start-all", () =>
{
    if (orchestrator.EmergencyStopEngaged)
        return Results.Conflict(new { error = "emergency_stop_engaged" });

    orchestrator.StartAll();
    return Results.Ok();
});

app.MapPost("/api/orchestrator/stop-all", async () =>
{
    await orchestrator.StopAllAsync();
    return Results.Ok();
});

bool autoStart = !string.Equals(
    Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_AUTOSTART"),
    "0",
    StringComparison.OrdinalIgnoreCase);
if (autoStart)
    orchestrator.StartAll();

try
{
    await app.RunAsync(cts.Token).ConfigureAwait(false);
}
catch (OperationCanceledException)
{
    /* shutdown */
}
finally
{
    await orchestrator.DisposeAsync().ConfigureAwait(false);
    supervisorRuntime.Dispose();
    directorRuntime.Dispose();
}

static string ResolveBind(string[] args)
{
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], "--bind", StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }

    return Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_BIND") ?? "127.0.0.1:8787";
}

static object ToBotDto(QaBotLiveSnapshot snap, bool includeDetail = false)
{
    var dto = new
    {
        snap.BotId,
        status = snap.Status.ToString(),
        snap.Account,
        snap.CharacterName,
        snap.Level,
        snap.ClassId,
        snap.ZoneRegion,
        snap.X,
        snap.Y,
        snap.Z,
        snap.CurrentGoal,
        snap.CurrentAction,
        snap.CurrentQuestId,
        snap.Kills,
        snap.Deaths,
        snap.Adena,
        snap.AnomalyCount,
        snap.RestartCount,
        snap.LastError,
        snap.LastUpdatedAt,
        logs = includeDetail ? snap.Logs.Snapshot() : null,
        anomalies = includeDetail ? snap.Anomalies.Snapshot() : null
    };
    return dto;
}

sealed record ApiKeyDto(string ApiKey);

sealed record DirectorApiKeyDto(string ProviderBaseUrl, string ApiKey);

sealed record DirectorApiKeyClearDto(string? ProviderBaseUrl);

sealed record QaPanelDirectorSettingsDto(
    string PanelMode,
    string ProviderBaseUrl,
    string Model,
    int MaxCallsPerHour,
    long MaxTokensPerHour,
    int MaxCallsPerDay,
    long MaxTokensPerDay)
{
    public QaPanelDirectorSettings ToSettings() =>
        new()
        {
            PanelMode = Enum.TryParse<QaPanelDirectorPanelMode>(PanelMode, ignoreCase: true, out var mode)
                ? mode
                : QaPanelDirectorPanelMode.Disabled,
            ProviderBaseUrl = string.IsNullOrWhiteSpace(ProviderBaseUrl)
                ? QaPanelDirectorSettings.DefaultOpenRouterBaseUrl
                : ProviderBaseUrl.Trim(),
            Model = string.IsNullOrWhiteSpace(Model) ? QaPanelDirectorSettings.DefaultModel : Model.Trim(),
            MaxCallsPerHour = MaxCallsPerHour,
            MaxTokensPerHour = MaxTokensPerHour,
            MaxCallsPerDay = MaxCallsPerDay,
            MaxTokensPerDay = MaxTokensPerDay,
        };
}

sealed record EmergencyStopResetDto(bool? Confirm);

sealed record QaPanelSupervisorSettingsDto(
    string PanelMode,
    string ProviderBaseUrl,
    string Model,
    int MaxCallsPerHour,
    long MaxTokensPerHour)
{
    public QaPanelSupervisorSettings ToSettings() =>
        new()
        {
            PanelMode = Enum.TryParse<QaPanelSupervisorPanelMode>(PanelMode, ignoreCase: true, out var mode)
                ? mode
                : QaPanelSupervisorPanelMode.StuckAndLifeReview,
            ProviderBaseUrl = string.IsNullOrWhiteSpace(ProviderBaseUrl)
                ? QaPanelSupervisorSettings.DefaultDeepSeekBaseUrl
                : ProviderBaseUrl.Trim(),
            Model = string.IsNullOrWhiteSpace(Model) ? QaPanelSupervisorSettings.DefaultModel : Model.Trim(),
            MaxCallsPerHour = MaxCallsPerHour > 0 ? MaxCallsPerHour : 60,
            MaxTokensPerHour = MaxTokensPerHour >= 0 ? MaxTokensPerHour : 500_000
        };
}

public partial class Program;
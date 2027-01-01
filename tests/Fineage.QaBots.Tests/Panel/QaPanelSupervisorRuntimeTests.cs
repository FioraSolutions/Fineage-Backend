using Fineage.QaBots.Panel;
using Fineage.QaBots.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Panel;

public sealed class QaPanelSupervisorRuntimeTests
{
    [Fact]
    public void Active_mode_without_api_key_resolves_to_offline_supervisor_mode()
    {
        var settings = new QaPanelSupervisorSettings { PanelMode = QaPanelSupervisorPanelMode.Active };
        Assert.Equal(QaSupervisorMode.Offline, settings.ResolveSupervisorMode(apiKeyConfigured: false));
        Assert.Equal(QaSupervisorMode.Http, settings.ResolveSupervisorMode(apiKeyConfigured: true));
    }

    [Fact]
    public async Task Notify_secrets_changed_rebuilds_host_without_throw()
    {
        string dir = Path.Combine(Path.GetTempPath(), "qa-panel-sup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var secrets = new QaPanelSecretsStore(Path.Combine(dir, "secrets.json"));
        using var runtime = new QaPanelSupervisorRuntime(secrets, new QaPanelHourlyBudget());
        secrets.WriteApiKey(string.Concat("aaaaaaaa", "bbbbbbbb", "cccccccc", "dddddddd"));
        runtime.NotifySecretsChanged();
        await using var host = runtime.CreateHost(new QaPanelReproSink(new QaPanelEventFeed()));
        Assert.NotNull(host);
    }

    [Fact]
    public void Hourly_budget_blocks_excess_calls()
    {
        var budget = new QaPanelHourlyBudget();
        var settings = () => new QaPanelSupervisorSettings { MaxCallsPerHour = 1, MaxTokensPerHour = 0 };
        var limiter = new QaPanelSupervisorRateLimiter(budget, settings);
        Assert.True(limiter.TryAcquireExternalCall());
        Assert.False(limiter.TryAcquireExternalCall());
    }
}
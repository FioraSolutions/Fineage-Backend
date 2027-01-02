using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class FineagePublicEndpointsTests
{
    [Fact]
    public void Production_allowed_origins_include_primary_and_legacy_website()
    {
        Clear(FineagePublicEndpoints.WebsiteOriginVariable);
        var origins = FineagePublicEndpoints.ProductionAllowedOrigins();
        Assert.Contains("https://fineage.world", origins);
        Assert.Contains("https://fineage.evpoint.by", origins);
    }

    [Fact]
    public void MergeConfiguredAllowedOrigins_keeps_transition_hosts()
    {
        string[] merged = FineagePublicEndpoints.MergeConfiguredAllowedOrigins(["https://fineage.world"]);
        Assert.Contains("https://fineage.world", merged);
        Assert.Contains("https://fineage.evpoint.by", merged);
        Assert.Contains("https://api-fineage.evpoint.by", merged);
        Assert.Contains("https://api.fineage.evpoint.by", merged);
    }

    [Fact]
    public void ResolveGameNetAdvertiseHost_uses_public_default_in_production()
    {
        string? prevEnv = Environment.GetEnvironmentVariable(FineageEnvironment.Variable);
        string? prevHost = Environment.GetEnvironmentVariable("FINEAGE_ZONE_HOST");
        try
        {
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, "production");
            Environment.SetEnvironmentVariable("FINEAGE_ZONE_HOST", null);
            Assert.Equal(FineagePublicEndpoints.PrimaryGameNetHost, FineagePublicEndpoints.ResolveGameNetAdvertiseHost());
        }
        finally
        {
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, prevEnv);
            Environment.SetEnvironmentVariable("FINEAGE_ZONE_HOST", prevHost);
        }
    }

    [Fact]
    public void ResolveGameNetAdvertiseHost_uses_loopback_in_development()
    {
        string? prevEnv = Environment.GetEnvironmentVariable(FineageEnvironment.Variable);
        string? prevHost = Environment.GetEnvironmentVariable("FINEAGE_ZONE_HOST");
        try
        {
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, "development");
            Environment.SetEnvironmentVariable("FINEAGE_ZONE_HOST", null);
            Assert.Equal("127.0.0.1", FineagePublicEndpoints.ResolveGameNetAdvertiseHost());
        }
        finally
        {
            Environment.SetEnvironmentVariable(FineageEnvironment.Variable, prevEnv);
            Environment.SetEnvironmentVariable("FINEAGE_ZONE_HOST", prevHost);
        }
    }

    [Fact]
    public void Account_and_download_urls_default_to_fineage_world()
    {
        Clear(FineagePublicEndpoints.WebsiteOriginVariable);
        Clear(FineagePublicEndpoints.DownloadBaseUrlVariable);
        Clear(FineagePublicEndpoints.AccountPageUrlVariable);
        Assert.Equal("https://dl.fineage.world", FineagePublicEndpoints.DownloadBaseUrl);
        Assert.Equal("https://fineage.world/account", FineagePublicEndpoints.AccountPageUrl);
    }

    static void Clear(string name) => Environment.SetEnvironmentVariable(name, null);
}
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Fineage.QaBots.Navigation;
using Fineage.QaBots.Panel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace Fineage.QaBots.Panel.Tests;

public sealed class NavigationHotspotPanelHttpTests
{
    [Fact]
    public async Task Get_and_clear_stuck_hotspots_endpoints()
    {
        var store = new NavigationHotspotStore(bucketSize: 256, maxBuckets: 64);
        store.Record(new StuckLocationSample(
            0, 83400, 147900, -3400, 22, 22, "panel-test", "stuck_recovery", DateTimeOffset.UtcNow, false));

        await using var app = await BuildAppAsync(store);
        var client = app.GetTestClient();

        using HttpResponseMessage get = await client.GetAsync("/api/navigation/stuck-hotspots?sinceMinutes=1440&minCount=1&limit=200");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        JsonDocument json = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync());
        Assert.Equal(1, json.RootElement.GetProperty("summary").GetProperty("totalStuckEvents").GetInt32());
        Assert.Equal(JsonValueKind.Array, json.RootElement.GetProperty("hotspots").ValueKind);
        Assert.True(json.RootElement.GetProperty("hotspots").GetArrayLength() >= 1);

        using HttpResponseMessage clear = await client.PostAsync("/api/navigation/stuck-hotspots/clear", content: null);
        Assert.Equal(HttpStatusCode.OK, clear.StatusCode);

        using HttpResponseMessage get2 = await client.GetAsync("/api/navigation/stuck-hotspots");
        JsonDocument json2 = await JsonDocument.ParseAsync(await get2.Content.ReadAsStreamAsync());
        Assert.Equal(0, json2.RootElement.GetProperty("summary").GetProperty("totalStuckEvents").GetInt32());
    }

    [Fact]
    public void ParseQuery_reads_sinceMinutes_minCount_limit()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.QueryString = new QueryString("?sinceMinutes=60&minCount=3&limit=5");
        StuckHotspotQuery q = QaPanelNavigationRoutes.ParseQuery(ctx.Request);
        Assert.Equal(60, q.SinceMinutes);
        Assert.Equal(3, q.MinCount);
        Assert.Equal(5, q.Limit);
    }

    static async Task<WebApplication> BuildAppAsync(NavigationHotspotStore store)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        WebApplication app = builder.Build();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api")
                && !QaPanelAuth.TryValidateBearer(context.Request.Headers.Authorization, "", out _, allowMissingOnLoopback: true))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            await next();
        });
        app.MapNavigationHotspotApi(store);
        await app.StartAsync();
        return app;
    }
}
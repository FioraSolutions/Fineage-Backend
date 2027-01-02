using Fineage.QaBots.Navigation;
using Microsoft.AspNetCore.Http;

namespace Fineage.QaBots.Panel;

public static class QaPanelNavigationRoutes
{
    public static void MapNavigationHotspotApi(this WebApplication app, NavigationHotspotStore store)
    {
        app.MapGet("/api/navigation/stuck-hotspots", (HttpRequest request) =>
        {
            StuckHotspotQuery query = ParseQuery(request);
            StuckHotspotQueryResult result = store.Query(query);
            return Results.Json(new
            {
                summary = new
                {
                    totalStuckEvents = result.Summary.TotalStuckEvents,
                    recoveryRate = result.Summary.RecoveryRate,
                    topTiles = result.Summary.TopRegions.Select(r => new
                    {
                        tile = r.TileLabel,
                        r.MapRegionX,
                        r.MapRegionY,
                        r.Count,
                        r.RecoveredCount,
                        recoveryRate = r.Count == 0 ? 0.0 : (double)r.RecoveredCount / r.Count
                    }),
                    topRegions = result.Summary.TopRegions.Select(r => new
                    {
                        tile = r.TileLabel,
                        r.MapRegionX,
                        r.MapRegionY,
                        r.Count,
                        r.RecoveredCount
                    })
                },
                hotspots = result.Hotspots.Select(h => new
                {
                    h.Tile,
                    h.MapRegionX,
                    h.MapRegionY,
                    h.BucketX,
                    h.BucketY,
                    centroidX = h.CentroidX,
                    centroidY = h.CentroidY,
                    centroidZ = h.CentroidZ,
                    h.Count,
                    h.RecoveredCount,
                    recoveryRate = h.RecoveryRate,
                    topReason = h.TopReason,
                    reasons = h.Reasons,
                    lastSeenUtc = h.LastSeenUtc,
                    sampleCoordinates = h.SampleCoordinates
                })
            });
        });

        app.MapPost("/api/navigation/stuck-hotspots/clear", () =>
        {
            store.Clear();
            return Results.Ok(new { cleared = true });
        });
    }

    public static StuckHotspotQuery ParseQuery(HttpRequest request)
    {
        int sinceMinutes = ParseQueryInt(request.Query, "sinceMinutes", 1440);
        int minCount = ParseQueryInt(request.Query, "minCount", 1);
        int limit = ParseQueryInt(request.Query, "limit", 200);
        return new StuckHotspotQuery(sinceMinutes, minCount, limit);
    }

    static int ParseQueryInt(IQueryCollection query, string key, int fallback)
    {
        if (query.TryGetValue(key, out var values) && values.Count > 0 && int.TryParse(values[0], out int parsed))
            return parsed;
        return fallback;
    }
}
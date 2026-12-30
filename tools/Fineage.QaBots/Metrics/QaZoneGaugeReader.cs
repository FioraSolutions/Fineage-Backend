using System.Globalization;
using System.Text.RegularExpressions;
using Fineage.LoadTest.Metrics;
using Fineage.QaBots.Reporting;

namespace Fineage.QaBots.Metrics;

public static class QaZoneGaugeReader
{
    public static QaZoneWorkloadGauges Read(PrometheusSample? sample, string? rawText)
    {
        if (sample is null && string.IsNullOrWhiteSpace(rawText))
            return new QaZoneWorkloadGauges();

        return new QaZoneWorkloadGauges
        {
            ZoneOnline = sample?.ZoneOnline ?? 0,
            ZoneConnections = sample?.ZoneEndpointConnections ?? ParseLabeledGauge(rawText, "fineage_connections", "zone"),
            CommandIngressQueued = sample?.CommandIngressQueued ?? ParseLong(rawText, "fineage_command_ingress_queued"),
            PersistPending = sample?.PersistPending ?? ParseLong(rawText, "fineage_persist_pending")
        };
    }

    public static bool BaselinesMatch(
        QaZoneWorkloadGauges pre,
        QaZoneWorkloadGauges post,
        long? preRss,
        long? postRss,
        out string? detail)
    {
        detail = null;
        if (post.ZoneOnline > pre.ZoneOnline + 2)
        {
            detail = $"fineage_zone_online {post.ZoneOnline} not near pre-soak {pre.ZoneOnline}";
            return false;
        }

        if (post.ZoneConnections > pre.ZoneConnections + 2)
        {
            detail =
                $"fineage_connections{{endpoint=zone}} {post.ZoneConnections} not near pre-soak {pre.ZoneConnections}";
            return false;
        }

        if (post.CommandIngressQueued > pre.CommandIngressQueued + 50)
        {
            detail =
                $"fineage_command_ingress_queued {post.CommandIngressQueued} not near pre-soak {pre.CommandIngressQueued}";
            return false;
        }

        if (post.PersistPending > pre.PersistPending + 25)
        {
            detail = $"fineage_persist_pending {post.PersistPending} not near pre-soak {pre.PersistPending}";
            return false;
        }

        if (preRss is long before && postRss is long after)
        {
            double growthMb = (after - before) / (1024.0 * 1024.0);
            double allowed = Math.Max(
                Fineage.LoadTest.Reporting.PerformanceGates.RssGrowthAbsoluteToleranceMb,
                before / (1024.0 * 1024.0) * Fineage.LoadTest.Reporting.PerformanceGates.RssGrowthPercentLimit / 100.0);
            if (growthMb > allowed)
            {
                detail = $"zone RSS grew {growthMb:0.0} MiB (allowed {allowed:0.0} MiB)";
                return false;
            }
        }

        return true;
    }

    static long ParseLabeledGauge(string? text, string metric, string endpoint)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        var match = Regex.Match(
            text,
            $@"{Regex.Escape(metric)}\{{endpoint=""{Regex.Escape(endpoint)}""\}}\s+(\d+)",
            RegexOptions.Multiline);
        return match.Success ? long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
    }

    static long ParseLong(string? text, string metric)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        var match = Regex.Match(text, $@"{Regex.Escape(metric)}\s+(\d+)", RegexOptions.Multiline);
        return match.Success ? long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
    }
}
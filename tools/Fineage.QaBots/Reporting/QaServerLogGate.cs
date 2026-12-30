using Fineage.LoadTest.Reporting;

namespace Fineage.QaBots.Reporting;

public sealed record QaLogGateFailure(string Message);

/// <summary>
/// Mandatory Login/Zone log scan for QA runs. Any Error template fails unless allowlisted with a GitHub issue ref.
/// </summary>
public static class QaServerLogGate
{
    /// <summary>GitHub issue number → distinctive template substring (must match <see cref="StructuredLogScanner"/> templates).</summary>
    public static readonly IReadOnlyDictionary<string, string> AllowlistedErrorTemplates =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // #918 — optional-geodata CI/load boots log missing region files as Error; production uses fetch-geodata + REQUIRED=1.
            ["918"] = "[geo] missing required region file(s):",
            // #1580 — EffectZone kit gaps at startup (skillIdLvl missing); fix in zone data.
            // TemplateOf truncates at 120 chars; match the stable prefix before "applied" is cut off.
            ["1580"] = "missing skillIdLvl — effects not",
        };

    public static QaLogGateFailure? Validate(IEnumerable<string> logPaths)
    {
        var paths = logPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        if (paths.Count == 0)
            return new QaLogGateFailure("server log gate: no Login/Zone log paths configured");

        StructuredLogSummary summary = StructuredLogScanner.Scan(paths);
        if (summary.MissingLogPaths is { Length: > 0 } missing)
            return new QaLogGateFailure($"server log gate: missing log file(s): {missing}");

        foreach (var err in summary.FirstErrors)
        {
            if (IsAllowlisted(err.Template))
                continue;
            return new QaLogGateFailure(
                $"server log gate: Error in server logs: {err.Template} — {err.FirstLine}");
        }

        return null;
    }

    static bool IsAllowlisted(string template)
    {
        foreach (var (_, pattern) in AllowlistedErrorTemplates)
        {
            if (string.IsNullOrEmpty(pattern))
                continue;
            if (template.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
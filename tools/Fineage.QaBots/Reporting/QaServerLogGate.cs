using Fineage.LoadTest.Reporting;

namespace Fineage.QaBots.Reporting;

public sealed record QaLogGateFailure(string Message);

/// <summary>
/// Mandatory Login/Zone log scan for QA runs. Any Error template fails unless allowlisted with a GitHub issue ref.
/// </summary>
public static class QaServerLogGate
{
    /// <summary>issue number → regex or template prefix allowed once.</summary>
    public static readonly IReadOnlyDictionary<string, string> AllowlistedErrorTemplates =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Example: ["1234"] = "some known benign template substring"
        };

    public static IReadOnlySet<string> SnapshotErrorTemplates(IEnumerable<string> logPaths) =>
        ScanDistinctErrorTemplates(logPaths).ToHashSet(StringComparer.Ordinal);

    public static QaLogGateFailure? Validate(
        IEnumerable<string> logPaths,
        IReadOnlySet<string>? baselineErrorTemplates = null)
    {
        var paths = logPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        if (paths.Count == 0)
            return new QaLogGateFailure("server log gate: no Login/Zone log paths configured");

        StructuredLogSummary summary = StructuredLogScanner.Scan(paths);
        if (summary.MissingLogPaths is { Length: > 0 } missing)
            return new QaLogGateFailure($"server log gate: missing log file(s): {missing}");

        baselineErrorTemplates ??= [];
        foreach (var err in summary.FirstErrors)
        {
            if (baselineErrorTemplates.Contains(err.Template))
                continue;
            if (IsAllowlisted(err.Template))
                continue;
            return new QaLogGateFailure(
                $"server log gate: new Error during QA run: {err.Template} — {err.FirstLine}");
        }

        return null;
    }

    static IEnumerable<string> ScanDistinctErrorTemplates(IEnumerable<string> logPaths) =>
        StructuredLogScanner.Scan(logPaths).FirstErrors.Select(e => e.Template);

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
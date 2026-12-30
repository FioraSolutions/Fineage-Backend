using System.Text.RegularExpressions;
using Fineage.LoadTest.Reporting;

namespace Fineage.QaBots.Reporting;

public sealed record QaLogGateFailure(string Message);

/// <summary>
/// One known startup/runtime Error message class; every substring must appear in the log message body.
/// </summary>
public sealed record QaKnownLogError(string Issue, IReadOnlyList<string> MessageMustContainAll);

/// <summary>
/// Mandatory Login/Zone log scan for QA runs. Any Error fails unless allowlisted with a GitHub issue ref.
/// </summary>
public static class QaServerLogGate
{
    static readonly Regex StructuredMessageRx =
        new(@"message=""([^""]*)""", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Allowed Error message bodies (matched on full message text, not truncated templates).</summary>
    public static readonly IReadOnlyList<QaKnownLogError> AllowlistedErrors =
    [
        new QaKnownLogError("918", ["[geo] missing required region file(s):"]),
        new QaKnownLogError(
            "1580",
            ["[zone] EffectZone", "missing skillIdLvl — effects not applied"]),
        new QaKnownLogError(
            "1582",
            ["[zone] BossZone", "missing oustX/oustY/oustZ"]),
        new QaKnownLogError(
            "1583",
            ["[zone] EffectZone", "targetClass", "is not applied"]),
        new QaKnownLogError(
            "1584",
            ["[zone] NoRestartZone", "missing restartTime"]),
        new QaKnownLogError(
            "1585",
            ["[zone] TownZone", "missing taxById"]),
    ];

    public static IReadOnlyList<QaDistinctLogError> CollectDistinctErrors(IEnumerable<string> logPaths) =>
        ScanErrorMessages(logPaths)
            .GroupBy(m => NormalizeDistinctKey(m), StringComparer.Ordinal)
            .Select(g => new QaDistinctLogError(g.Key, g.First(), g.Count()))
            .OrderBy(e => e.NormalizedKey, StringComparer.Ordinal)
            .ToList();

    public static QaLogGateFailure? Validate(IEnumerable<string> logPaths)
    {
        var paths = logPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        if (paths.Count == 0)
            return new QaLogGateFailure("server log gate: no Login/Zone log paths configured");

        StructuredLogSummary summary = StructuredLogScanner.Scan(paths);
        if (summary.MissingLogPaths is { Length: > 0 } missing)
            return new QaLogGateFailure($"server log gate: missing log file(s): {missing}");

        var distinct = CollectDistinctErrors(paths);
        var blocked = distinct.Where(e => !IsAllowlisted(e.SampleMessage)).ToList();
        if (blocked.Count == 0)
            return null;

        var lines = new List<string> { $"server log gate: {blocked.Count} unallowlisted Error message(s):" };
        foreach (var err in blocked)
        {
            string countSuffix = err.OccurrenceCount > 1 ? $" (×{err.OccurrenceCount})" : "";
            lines.Add($"  - {err.SampleMessage}{countSuffix}");
        }

        lines.Add("Known allowlisted patterns (issue → required message substrings):");
        foreach (var known in AllowlistedErrors)
            lines.Add($"  - #{known.Issue}: {string.Join(" + ", known.MessageMustContainAll)}");

        return new QaLogGateFailure(string.Join(Environment.NewLine, lines));
    }

    public static bool IsAllowlisted(string messageBody)
    {
        foreach (var known in AllowlistedErrors)
        {
            if (known.MessageMustContainAll.All(part =>
                    messageBody.Contains(part, StringComparison.Ordinal)))
                return true;
        }

        return false;
    }

    internal static IEnumerable<string> ScanErrorMessages(IEnumerable<string> logPaths)
    {
        foreach (string path in logPaths)
        {
            if (!File.Exists(path))
                continue;

            foreach (string line in File.ReadLines(path))
            {
                if (!IsErrorLine(line))
                    continue;

                string? message = TryExtractMessageBody(line);
                if (IsActionableErrorMessage(message))
                    yield return message!;
            }
        }
    }

    /// <summary>Ignore .NET stack frames and other non-game Error lines that share hosting logs.</summary>
    static bool IsActionableErrorMessage(string? messageBody)
    {
        if (string.IsNullOrWhiteSpace(messageBody))
            return false;
        if (messageBody.StartsWith("at ", StringComparison.Ordinal))
            return false;
        if (messageBody.StartsWith("---", StringComparison.Ordinal))
            return false;
        // Fineage structured logs: message= bodies; bracketed zone/geo tags; zone tick overrun text.
        if (messageBody.Contains('[', StringComparison.Ordinal))
            return true;
        if (messageBody.StartsWith("command ingress", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    static bool IsErrorLine(string line)
    {
        if (StructuredLogScanner.LineLevel(line) == "Error")
            return true;
        return line.Contains(" ERR ", StringComparison.OrdinalIgnoreCase)
            || line.Contains("\tERR\t", StringComparison.OrdinalIgnoreCase);
    }

    static string? TryExtractMessageBody(string line)
    {
        var m = StructuredMessageRx.Match(line);
        if (m.Success)
            return m.Groups[1].Value;

        int err = line.IndexOf(" ERR ", StringComparison.OrdinalIgnoreCase);
        if (err < 0)
            err = line.IndexOf("\tERR\t", StringComparison.OrdinalIgnoreCase);
        if (err >= 0)
            return line[(err + 5)..].Trim();

        return line.Trim();
    }

    static string NormalizeDistinctKey(string messageBody) =>
        Regex.Replace(messageBody, @"'[^']*'", "'*'", RegexOptions.CultureInvariant);

    public sealed record QaDistinctLogError(string NormalizedKey, string SampleMessage, int OccurrenceCount);
}
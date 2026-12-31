using System.Text;
using System.Text.Json;

namespace Fineage.QaBots.Reporting;

public static class QaReportWriter
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static async Task WriteAsync(QaReport report, string reportDir, string reproCommand, CancellationToken ct)
    {
        Directory.CreateDirectory(reportDir);
        string jsonPath = Path.Combine(reportDir, "qa-report.json");
        string mdPath = Path.Combine(reportDir, "qa-report.md");
        string json = JsonSerializer.Serialize(report, JsonOptions);
        if (QaSecretRedactor.ContainsForbiddenSecret(json))
            throw new InvalidOperationException("refusing to write secrets into qa-report.json");
        await File.WriteAllTextAsync(jsonPath, json, ct);
        await File.WriteAllTextAsync(mdPath, RenderMarkdown(report, reproCommand), ct);
    }

    static string RenderMarkdown(QaReport report, string reproCommand)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# QA report — {report.Scenario}");
        sb.AppendLine();
        sb.AppendLine($"- **Passed:** {(report.Passed ? "yes" : "no")}");
        sb.AppendLine($"- **Run id:** {report.RunId}");
        sb.AppendLine($"- **Seed:** {report.Seed} (bot RNG only; server timing/RNG not fixed)");
        sb.AppendLine($"- **Started:** {report.StartedAt:O}");
        sb.AppendLine($"- **Ended:** {report.EndedAt:O}");
        sb.AppendLine($"- **Accounts:** {string.Join(", ", report.BotAccounts)}");
        if (!report.Passed && report.FailureSummary is { } fail)
            sb.AppendLine($"- **Failure:** {fail}");
        if (report.Perf is { } perf)
        {
            sb.AppendLine($"- **Perf gates:** {(perf.GatesPassed ? "pass" : "FAIL")} (`{perf.GateScenarioName}`)");
            sb.AppendLine(
                $"- **Tick p99:** {perf.TickP99Ms:0.0} ms; **command→mailboxes p99:** {perf.CommandToMailboxesP99Ms:0.0} ms");
            if (perf.PerfFailureMayBeIssue1576)
            {
                sb.AppendLine($"- **Note:** failure may be perf regression [#1576]({QaPerfGateEvaluator.Issue1576Url})");
                if (perf.Issue1576Note is { } note)
                    sb.AppendLine($"- **#1576:** {note}");
            }
        }

        if (report.ZoneBaseline is { } baseline)
        {
            sb.AppendLine($"- **Post-logout baseline:** {(baseline.Passed ? "pass" : "FAIL")}");
        }

        if (report.RunnerHealth is { } runner)
        {
            sb.AppendLine(
                $"- **Runner health:** {(runner.Passed ? "pass" : "FAIL")} (max lag {runner.MaxSchedulerLagMs:0} ms)");
        }

        sb.AppendLine();
        sb.AppendLine("## Repro (best effort)");
        sb.AppendLine();
        sb.AppendLine("```bash");
        sb.AppendLine(reproCommand.Trim());
        sb.AppendLine("```");
        sb.AppendLine();
        sb.AppendLine("## Anomalies");
        sb.AppendLine();
        if (report.Anomalies.Count == 0)
        {
            sb.AppendLine("None.");
            return sb.ToString();
        }

        foreach (var a in report.Anomalies)
        {
            sb.AppendLine($"### {a.Invariant} / {a.ErrorCode} (bot {a.BotId}, repeats {a.RepeatCount})");
            sb.AppendLine();
            sb.AppendLine(a.Summary);
            sb.AppendLine();
        }

        return sb.ToString();
    }
}
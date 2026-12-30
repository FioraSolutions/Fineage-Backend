using System.Diagnostics;
using Fineage.QaBots;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Scenarios;

if (args.Length > 0 && string.Equals(args[0], "run", StringComparison.OrdinalIgnoreCase))
    args = args[1..];

if (args.Length == 0 || args.Contains("-h") || args.Contains("--help"))
{
    Console.WriteLine("Fineage.QaBots.Runner — run --scenario <yaml> [--report-dir dir] [--run-id id] [--login-log path] [--zone-log path]");
    return;
}

string? scenarioPath = Arg(args, "--scenario");
if (scenarioPath == null)
{
    Console.Error.WriteLine("missing --scenario");
    Environment.ExitCode = 1;
    return;
}

string reportDir = Arg(args, "--report-dir") ?? Path.Combine("local-logs", "qa", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
string runId = Arg(args, "--run-id") ?? Guid.NewGuid().ToString("N")[..8];
var runOptions = new QaRunOptions
{
    LoginLogPath = Arg(args, "--login-log"),
    ZoneLogPath = Arg(args, "--zone-log")
};

var scenario = QaScenarioLoader.Load(scenarioPath);
string commit = ResolveCommit();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

QaReport report;
try
{
    var coordinator = new QaRunCoordinator();
    report = await coordinator.RunAsync(scenario, runId, commit, cts.Token, runOptions);
}
catch (Exception ex)
{
    report = new QaReport
    {
        Scenario = scenario.Name,
        Seed = scenario.Seed,
        RunId = runId,
        Commit = commit,
        StartedAt = DateTimeOffset.UtcNow,
        EndedAt = DateTimeOffset.UtcNow,
        BotAccounts = [],
        Passed = false,
        FailureSummary = ex.ToString(),
        InvariantSummary = new QaInvariantSummary(0, 1)
    };
}

string repro =
    $"dotnet tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll run " +
    $"--scenario {scenarioPath} --report-dir {reportDir} --run-id {runId}";

await QaReportWriter.WriteAsync(report, reportDir, repro, CancellationToken.None);

if (!report.Passed)
    Environment.ExitCode = 1;

Console.WriteLine(report.Passed ? "qa smoke passed" : $"qa smoke failed: {report.FailureSummary}");
return;

static string? Arg(string[] args, string name)
{
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }

    return null;
}

static string ResolveCommit()
{
    try
    {
        var psi = new ProcessStartInfo("git", "rev-parse HEAD")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc == null)
            return "unknown";
        string output = proc.StandardOutput.ReadToEnd().Trim();
        proc.WaitForExit(5000);
        return string.IsNullOrWhiteSpace(output) ? "unknown" : output;
    }
    catch
    {
        return "unknown";
    }
}
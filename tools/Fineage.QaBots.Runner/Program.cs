using System.Diagnostics;
using Fineage.QaBots;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Supervisor;
using Fineage.QaBots.Supervisor.LifeReview;

if (args.Length > 0 && string.Equals(args[0], "scan-server-logs", StringComparison.OrdinalIgnoreCase))
{
    var paths = args[1..].Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
    if (paths.Count == 0)
    {
        Console.Error.WriteLine("usage: scan-server-logs <login-or-zone-log> [...]");
        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine("=== Distinct Login/Zone Error messages ===");
    foreach (var err in QaServerLogGate.CollectDistinctErrors(paths))
    {
        string tag = QaServerLogGate.IsAllowlisted(err.SampleMessage) ? "allowlisted" : "BLOCKED";
        string countSuffix = err.OccurrenceCount > 1 ? $" (×{err.OccurrenceCount})" : "";
        Console.WriteLine($"[{tag}] {err.SampleMessage}{countSuffix}");
    }

    var gateFail = QaServerLogGate.Validate(paths);
    if (gateFail is not null)
    {
        Console.Error.WriteLine();
        Console.Error.WriteLine(gateFail.Message);
        Environment.ExitCode = 1;
    }

    return;
}

if (args.Length > 0 && string.Equals(args[0], "run", StringComparison.OrdinalIgnoreCase))
    args = args[1..];

if (args.Length == 0 || args.Contains("-h") || args.Contains("--help"))
{
    Console.WriteLine(
        "Fineage.QaBots.Runner — run --scenario <yaml> [...] | scan-server-logs <log> [...]");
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
bool requirePerfGates = args.Any(a => string.Equals(a, "--require-perf-gates", StringComparison.OrdinalIgnoreCase));
int? zonePid = int.TryParse(Arg(args, "--zone-pid"), out int pid) ? pid : null;
var runOptions = new QaRunOptions
{
    LoginLogPath = Arg(args, "--login-log"),
    ZoneLogPath = Arg(args, "--zone-log"),
    ZonePid = zonePid,
    RequirePerfGates = requirePerfGates,
    ReportDir = reportDir
};

var supervisorMode = QaSupervisorFactory.ParseModeFromEnvironment();
QaSupervisorStartup.ValidateForRunner(supervisorMode);
_ = QaLifeReviewInterval.ParseFromEnvironment();

var scenario = QaScenarioLoader.Load(scenarioPath);
string commit = ResolveCommit();

using var cts = new CancellationTokenSource();
int scenarioWallSeconds = QaScenarioTiming.WallClockSeconds(scenario) + 45;
cts.CancelAfter(TimeSpan.FromSeconds(scenarioWallSeconds));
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
catch (OperationCanceledException)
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
        FailureSummary = $"runner canceled after {scenarioWallSeconds}s wall clock",
        InvariantSummary = new QaInvariantSummary(0, 1)
    };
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
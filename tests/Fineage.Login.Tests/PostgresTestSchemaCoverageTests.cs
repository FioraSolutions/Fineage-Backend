using System.Text.RegularExpressions;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>Ensures every login test class that uses <c>PostgresTestSchema</c> is in the CI postgres suite.</summary>
public sealed class PostgresTestSchemaCoverageTests
{
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Fineage.Backend.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root (Fineage.Backend.slnx).");
    }

    static string LoginTestProjectDir() =>
        Path.Combine(RepoRoot(), "tests", "Fineage.Login.Tests");

    [Fact]
    public void Every_login_file_using_postgres_test_schema_declares_postgres_trait_and_collection()
    {
        var violations = new List<string>();
        foreach (string file in Directory.EnumerateFiles(LoginTestProjectDir(), "*.cs", SearchOption.TopDirectoryOnly))
        {
            if (file.EndsWith("PostgresTestSchemaCoverageTests.cs", StringComparison.Ordinal))
                continue;
            string source = File.ReadAllText(file);
            if (!source.Contains("PostgresTestSchema.Create", StringComparison.Ordinal))
                continue;
            if (!source.Contains("[Trait(\"Category\", \"Postgres\")]", StringComparison.Ordinal))
                violations.Add($"{Path.GetFileName(file)}: missing [Trait(\"Category\", \"Postgres\")]");
            if (!source.Contains(nameof(PostgresLoginIntegrationCollection), StringComparison.Ordinal))
                violations.Add($"{Path.GetFileName(file)}: missing {nameof(PostgresLoginIntegrationCollection)}");
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Integration_handoff_filter_includes_postgres_category()
    {
        string workflow = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "build-and-test.yml"));
        Match filter = Regex.Match(workflow, @"integration-handoff-postgres:[\s\S]*?test_filter:\s*(.+)", RegexOptions.Multiline);
        Assert.True(filter.Success, "integration-handoff-postgres test_filter not found in build-and-test.yml");
        string expression = filter.Groups[1].Value.Trim();
        Assert.Contains("Category=Postgres", expression, StringComparison.Ordinal);
    }
}
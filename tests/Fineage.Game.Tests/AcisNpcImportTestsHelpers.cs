namespace Fineage.Game.Tests;

internal static class AcisNpcImportTestsHelpers
{
    internal static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10; i++)
        {
            if (File.Exists(Path.Combine(dir, "AGENTS.md")))
                return dir;
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }

        throw new DirectoryNotFoundException("Could not locate repo root (AGENTS.md).");
    }
}
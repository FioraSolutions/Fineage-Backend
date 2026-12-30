namespace Fineage.Login.Tests;

static class RepoPaths
{
    public static string Root { get; } = LocateRoot();

    static string LocateRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Fineage-Backend.sln"))
                || Directory.Exists(Path.Combine(dir.FullName, "docs", "sql")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Fineage-Backend repository root not found from test base directory.");
    }
}
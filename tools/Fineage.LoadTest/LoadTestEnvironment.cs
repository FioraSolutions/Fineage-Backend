namespace Fineage.LoadTest;

public static class LoadTestEnvironment
{
    public const string PasswordVariable = "FINEAGE_LOGIN_LOADTEST_PASSWORD";

    public static string RequirePassword()
    {
        string? password = Environment.GetEnvironmentVariable(PasswordVariable);
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                $"{PasswordVariable} is required for Fineage.LoadTest.");
        }

        return password;
    }
}
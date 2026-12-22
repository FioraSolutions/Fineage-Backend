namespace Fineage.Net.Host;

static class NetHostLog
{
    public static void Warn(string message) =>
        Console.Error.WriteLine($"{DateTimeOffset.UtcNow:O} warn: {message}");

    public static void Information(string message) =>
        Console.Error.WriteLine($"{DateTimeOffset.UtcNow:O} information: {message}");

    public static void Error(string message) =>
        Console.Error.WriteLine($"{DateTimeOffset.UtcNow:O} error: {message}");
}
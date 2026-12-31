namespace Fineage.Accounts;

/// <summary>Optional persist-layer warnings when the Zone logger is not referenced (#1586).</summary>
public static class AccountsDiag
{
    public static Action<string> Warn { get; set; } =
        static message => System.Diagnostics.Trace.WriteLine(message);
}
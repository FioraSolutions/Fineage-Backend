namespace Fineage.QaBots.Sdk;

/// <summary>
/// Login account names are 3–16 alphanumerics (<see cref="Fineage.Accounts.NameRules.IsAccountName"/>).
/// Load-test bots append a five-digit bot id (<see cref="Fineage.LoadTest.Bot.BotIdentity.AccountName"/>).
/// </summary>
public static class QaAccountPrefix
{
    public const int MaxAccountLength = 16;
    const int BotIdSuffixLength = 5;
    const int MaxPrefixLength = MaxAccountLength - BotIdSuffixLength;
    const string Base36 = "0123456789abcdefghijklmnopqrstuvwxyz";

    public static string ForRun(string accountPrefix, string runId, bool appendRunId)
    {
        string readable = SanitizeAlnum(accountPrefix);
        if (readable.Length == 0)
            throw new InvalidOperationException("QA scenario accountPrefix has no alphanumerics after sanitization");

        if (!appendRunId)
            return Truncate(readable, MaxPrefixLength);

        string tag = RunIdTag(runId);
        string combined = readable.Length + tag.Length <= MaxPrefixLength
            ? readable + tag
            : Truncate(readable, Math.Max(1, MaxPrefixLength - tag.Length)) + tag;

        return Truncate(combined, MaxPrefixLength);
    }

    static string RunIdTag(string runId)
    {
        if (string.IsNullOrWhiteSpace(runId))
            return "000000";

        string direct = SanitizeAlnum(runId);
        if (direct.Length is >= 4 and <= 6)
            return direct;

        return StableHashTag(runId, length: 6);
    }

    static string SanitizeAlnum(string value)
    {
        var chars = new char[value.Length];
        int n = 0;
        foreach (char ch in value)
        {
            if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
                chars[n++] = char.ToLowerInvariant(ch);
        }

        return n == 0 ? "" : new string(chars, 0, n);
    }

    static string StableHashTag(string runId, int length)
    {
        uint hash = 2166136261;
        foreach (char ch in runId)
        {
            hash ^= char.ToLowerInvariant(ch);
            hash *= 16777619;
        }

        var tag = new char[length];
        for (int i = length - 1; i >= 0; i--)
        {
            tag[i] = Base36[(int)(hash % 36)];
            hash /= 36;
        }

        return new string(tag);
    }

    static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
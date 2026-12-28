namespace Fineage.Zone.Net;

/// <summary>
/// Game-level bypass and user-command failures are already expressed to the player (SystemMessage, HTML) or
/// are intentionally silent (Mobius drops invalid HTML actions). The Unity client has no bypass lock and prints
/// unknown <c>Reject</c> <see cref="Fineage.Net.Contract.RejectMsg.Message"/> strings in SystemChat (#1513), so
/// ingress must not send <c>NetOpcode.Reject</c> for these outcomes.
/// </summary>
static class ZoneGameplayIngressRefusal
{
    const int LogBudgetMs = 1_000;
    const int CommandLogMax = 96;

    static readonly object Gate = new();
    static readonly Dictionary<long, long> LastLogMsByKey = new();

    internal static void LogBypassRefused(ZoneSession session, int npcObjectId, string? command, string code)
    {
        if (!ShouldLog(session.ObjectId, code))
            return;

        string cmd = SanitizeCommand(command);
        ZoneLog.Warn(
            $"bypass refused session={session.WireSessionId} object={session.ObjectId} npc={npcObjectId} code={code} command={cmd}");
    }

    internal static void LogUserCommandRefused(ZoneSession session, int commandId, string code)
    {
        if (!ShouldLog(session.ObjectId, code))
            return;

        ZoneLog.Warn(
            $"user_command refused session={session.WireSessionId} object={session.ObjectId} commandId={commandId} code={code}");
    }

    static bool ShouldLog(int objectId, string code)
    {
        long key = ((long)objectId << 32) | (uint)StringComparer.Ordinal.GetHashCode(code);
        long now = Environment.TickCount64;
        lock (Gate)
        {
            if (LastLogMsByKey.TryGetValue(key, out long last) && now - last < LogBudgetMs)
                return false;
            LastLogMsByKey[key] = now;
            return true;
        }
    }

    static string SanitizeCommand(string? command)
    {
        if (string.IsNullOrEmpty(command))
            return "";

        var text = command.Trim();
        if (text.Length > CommandLogMax)
            text = string.Concat(text.AsSpan(0, CommandLogMax), "...");

        foreach (char c in text)
        {
            if (char.IsControl(c))
                return "[control_chars]";
        }

        return text;
    }
}
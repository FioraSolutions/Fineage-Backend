using System.Security.Cryptography;
using System.Text;
using Fineage.Protocol;

namespace Fineage.QaBots.Oracle;

/// <summary>Clan business rules keyed to Mobius CT0 / pinned aCis Interlude (see <see cref="ClanProtocol"/>).</summary>
public static class AcisClanOracle
{
    public static int MinCreateLevel => ClanProtocol.MinCreateLevel;

    public static string? CreateRefuseCode(int playerLevel, bool alreadyInClan) =>
        playerLevel < MinCreateLevel
            ? ClanProtocol.Level
            : alreadyInClan
                ? ClanProtocol.Member
                : null;

    public static string LeaderLeaveRefuseCode => ClanProtocol.LeaderLeave;

    public static long JoinPenaltyMillis => ClanProtocol.JoinDays * ClanProtocol.DayMillis;

    public static string UniqueClanNameForRun(string runId, int botId)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{runId}:{botId}"));
        string token = Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        string name = $"qa{token}{botId}";
        if (name.Length > ClanProtocol.MaxNameLength)
            name = name[..ClanProtocol.MaxNameLength];
        if (name.Length < ClanProtocol.MinNameLength)
            name = name.PadRight(ClanProtocol.MinNameLength, 'z');
        return name;
    }
}
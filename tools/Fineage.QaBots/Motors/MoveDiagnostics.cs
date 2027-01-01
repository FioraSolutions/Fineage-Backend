using System.Text;

namespace Fineage.QaBots.Motors;

public static class MoveDiagnostics
{
    public static string BuildTrace(
        string command,
        string? serverReply,
        int legs,
        int startX,
        int startY,
        int startZ,
        int endX,
        int endY,
        int endZ)
    {
        var sb = new StringBuilder();
        sb.Append("command=").Append(command);
        sb.Append(" server=").Append(serverReply ?? "none");
        sb.Append(" legs=").Append(legs);
        sb.Append(" start=").Append(startX).Append(',').Append(startY).Append(',').Append(startZ);
        sb.Append(" end=").Append(endX).Append(',').Append(endY).Append(',').Append(endZ);
        return sb.ToString();
    }
}
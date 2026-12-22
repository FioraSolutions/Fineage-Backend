using Fineage.Protocol.Security;
using Fineage.Protocol.Telemetry;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Logs and counts a reason-coded validation failure; does not mutate world state.</summary>
    internal string? FailValidation(
        ZoneSession session,
        string command,
        in CommandValidationResult result)
    {
        if (result.IsOk)
            throw new ArgumentException("validation result must be a failure", nameof(result));
        string tag = result.Reason.MetricTag();
        ZoneLog.Warn(
            $"command {command} for object {session.ObjectId} refused: {result.WireCode} ({tag}): {result.Message}");
        FineageTelemetry.NoteZoneCommandRejection(CommandSourceTags.Tag(CommandSource.Player), tag);
        RecordGameplayCommandReject(session, command, result);
        return result.WireCode;
    }
}
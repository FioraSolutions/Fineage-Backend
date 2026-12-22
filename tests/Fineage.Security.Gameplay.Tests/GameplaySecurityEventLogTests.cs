using Fineage.Accounts.Security;
using Fineage.Security.Gameplay;
using Xunit;

namespace Fineage.Security.Gameplay.Tests;

public sealed class GameplaySecurityEventLogTests
{
    [Theory]
    [InlineData(SecurityEventKinds.GameplayCommandRejected)]
    [InlineData(SecurityEventKinds.MovementAnomaly)]
    [InlineData(SecurityEventKinds.CombatAnomaly)]
    public void Gameplay_security_events_format_without_raw_secrets(string kind)
    {
        SecurityClientIpHasher hasher = new(new byte[32]);
        SecurityEvent securityEvent = kind switch
        {
            SecurityEventKinds.GameplayCommandRejected => SecurityEvent.GameplayCommandRejected(
                7, "hero", "drop_item", "ownership", "msg=test"),
            SecurityEventKinds.MovementAnomaly => SecurityEvent.MovementAnomaly(
                7, "hero", "extreme_position_drift", "dxy=9000"),
            SecurityEventKinds.CombatAnomaly => SecurityEvent.CombatAnomaly(
                7, "hero", "attack_out_of_region", "dist=9000"),
            _ => throw new InvalidOperationException(),
        };

        string line = SecurityEventLog.FormatKeyValueLine(securityEvent, hasher);
        Assert.Contains($"event={kind}", line, StringComparison.Ordinal);
        Assert.DoesNotContain("password=", line, StringComparison.OrdinalIgnoreCase);
    }
}
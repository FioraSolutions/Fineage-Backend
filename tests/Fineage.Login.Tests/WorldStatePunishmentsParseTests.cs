using Fineage.Accounts;
using Fineage.Game.Punishment;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class WorldStatePunishmentsParseTests
{
    const string Where = "database world_state system='punishment' revision=1";

    [Fact]
    public void Null_rows_in_punishment_json_throws_fail_closed()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            WorldStatePunishments.ParsePunishmentDocument(
                PunishmentStateJson.SchemaVersion,
                """{"schemaVersion":1,"rows":null}""",
                Where));
        Assert.Contains(PunishmentStateJson.System, ex.Message, StringComparison.Ordinal);
        Assert.Contains("null Rows", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_rows_property_in_punishment_json_throws_fail_closed()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            WorldStatePunishments.ParsePunishmentDocument(
                PunishmentStateJson.SchemaVersion,
                """{"schemaVersion":1}""",
                Where));
        Assert.Contains("missing Rows", ex.Message, StringComparison.Ordinal);
    }
}
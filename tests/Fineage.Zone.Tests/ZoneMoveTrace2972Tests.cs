using System.Text.RegularExpressions;
using Fineage.Zone;
using Fineage.Zone.Diagnostics;
using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZoneMoveTrace2972Tests
{
    static readonly Regex PiiPattern = new(
        @"(?i)(name|account|host|port|ip\b|\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})",
        RegexOptions.Compiled);

    [Fact]
    public void ResolveEnabled_is_false_unless_explicitly_on()
    {
        Assert.False(ZoneMoveTrace2972.ResolveEnabled(null));
        Assert.False(ZoneMoveTrace2972.ResolveEnabled(""));
        Assert.False(ZoneMoveTrace2972.ResolveEnabled("0"));
        Assert.True(ZoneMoveTrace2972.ResolveEnabled("1"));
        Assert.True(ZoneMoveTrace2972.ResolveEnabled("true"));
    }

    [Fact]
    public void Enabled_by_default_matches_env_resolver()
    {
        // Cloud/test hosts leave FINEAGE_ZONE_MOVE_TRACE_2972 unset; diagnostics must not run.
        string? prior = Environment.GetEnvironmentVariable(ZoneMoveTrace2972.Variable);
        try
        {
            Environment.SetEnvironmentVariable(ZoneMoveTrace2972.Variable, null);
            Assert.False(ZoneMoveTrace2972.ResolveEnabled(Environment.GetEnvironmentVariable(ZoneMoveTrace2972.Variable)));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ZoneMoveTrace2972.Variable, prior);
        }
    }

    [Fact]
    public async Task Trace_records_structured_events_and_flushes_without_pii()
    {
        bool prior = ZoneMoveTrace2972.Enabled;
        string path = Path.Combine(Path.GetTempPath(), $"zone-move-trace-2972-{Guid.NewGuid():N}.jsonl");
        try
        {
            ZoneMoveTrace2972.Enabled = true;
            ZoneMoveTrace2972.ClearForTests();

            var kit = new NetTestKit(
                loadTestCombat: LoadTestCombatSettings.Disabled,
                SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
                {
                    ["trace"] = new("trace", true, [])
                }),
                "trace");
            var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
            _ = kit.Record();
            int startX = player.X;
            Assert.Null(await kit.World.TryMoveAsync(session, startX + 120, player.Y, player.Z, CancellationToken.None));

            Assert.True(ZoneMoveTrace2972.BufferedEventCount > 0);

            Assert.True(kit.World.ValidateClientPosition(
                session, startX + 5_000, player.Y, player.Z, out _, out _));

            ZoneMoveTrace2972.FlushToFile(path);
            Assert.Equal(0, ZoneMoveTrace2972.BufferedEventCount);
            Assert.True(File.Exists(path));
            string text = File.ReadAllText(path);
            Assert.Contains("\"ev\":\"timed_segment_start\"", text, StringComparison.Ordinal);
            Assert.Contains($"\"obj\":{player.ObjectId}", text, StringComparison.Ordinal);
            Assert.Contains("\"ev\":\"validate_drift\"", text, StringComparison.Ordinal);
            Assert.DoesNotMatch(PiiPattern, text);
        }
        finally
        {
            ZoneMoveTrace2972.Enabled = prior;
            ZoneMoveTrace2972.ClearForTests();
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task Trace_does_not_change_movement_or_validation_outcomes()
    {
        bool prior = ZoneMoveTrace2972.Enabled;
        try
        {
            var kit = new NetTestKit(
                loadTestCombat: LoadTestCombatSettings.Disabled,
                SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
                {
                    ["parity"] = new("parity", true, [])
                }),
                "parity");
            var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
            _ = kit.Record();

            ZoneMoveTrace2972.Enabled = false;
            ZoneMoveTrace2972.ClearForTests();
            int destX = player.X + 90;
            Assert.Null(await kit.World.TryMoveAsync(session, destX, player.Y, player.Z, CancellationToken.None));
            bool moveActiveOff = player.MoveActive;
            int destOff = player.MoveDestX;
            int xOff = player.X;
            bool driftOff = kit.World.ValidateClientPosition(session, destX, player.Y, player.Z, out int dxyOff, out _);

            kit.Now = kit.Now.AddSeconds(5);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
            int xAfterOff = player.X;

            kit = new NetTestKit(
                loadTestCombat: LoadTestCombatSettings.Disabled,
                SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
                {
                    ["parity"] = new("parity", true, [])
                }),
                "parity");
            (session, player) = await kit.EnterAsync(classId: 0, race: 0);
            _ = kit.Record();

            ZoneMoveTrace2972.Enabled = true;
            ZoneMoveTrace2972.ClearForTests();
            destX = player.X + 90;
            Assert.Null(await kit.World.TryMoveAsync(session, destX, player.Y, player.Z, CancellationToken.None));
            bool moveActiveOn = player.MoveActive;
            int destOn = player.MoveDestX;
            int xOn = player.X;
            bool driftOn = kit.World.ValidateClientPosition(session, destX, player.Y, player.Z, out int dxyOn, out _);

            kit.Now = kit.Now.AddSeconds(5);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
            int xAfterOn = player.X;

            Assert.Equal(moveActiveOff, moveActiveOn);
            Assert.Equal(destOff, destOn);
            Assert.Equal(xOff, xOn);
            Assert.Equal(driftOff, driftOn);
            Assert.Equal(dxyOff, dxyOn);
            Assert.Equal(xAfterOff, xAfterOn);
            Assert.True(ZoneMoveTrace2972.BufferedEventCount > 0);
        }
        finally
        {
            ZoneMoveTrace2972.Enabled = prior;
            ZoneMoveTrace2972.ClearForTests();
        }
    }
}
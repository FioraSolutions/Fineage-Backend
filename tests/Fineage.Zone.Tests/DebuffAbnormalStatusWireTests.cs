using System.Collections.Immutable;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis Interlude C6 debuff icons: real <see cref="NetOpcode.AbnormalStatusUpdate"/> encoding via
/// <see cref="ZoneWorld.ApplyAbnormalFromSkill"/> fan-out (same path as a landed combat debuff).
/// Refs FioraSolutions/Fineage#2223 step 1 (tests only).
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class DebuffAbnormalStatusWireTests
{
    const int X = NetMoveVisibilityRig.X0;
    const int Y = NetMoveVisibilityRig.Y0;
    const int Z = NetMoveVisibilityRig.Z0;
    const int FixedDurationSeconds = 120;

    static CancellationToken Ct => CancellationToken.None;

    /// <summary>Pinned datapack expectations (skills.json / aCis Interlude C6).</summary>
    public static TheoryData<int, int, string, string> SevenDebuffs { get; } = new()
    {
        { 1168, 1, "POISON", "DOT_POISON" },
        { 92, 1, "STUN", "STUN" },
        { 1069, 1, "SLEEP", "SLEEP" },
        { 1201, 1, "ROOT_MAGICALLY", "ROOT" },
        { 1092, 1, "TURN_FLEE", "TURN_FLEE" },
        { 1064, 1, "SILENCE", "SILENCE" },
        { 1170, 1, "PARALYZE", "FLESH_STONE" },
    };

    [Theory]
    [MemberData(nameof(SevenDebuffs))]
    public async Task Landed_debuff_abnormal_status_update_is_identical_on_self_watcher_and_late_aoi(
        int skillId,
        int skillLevel,
        string expectedSlot,
        string expectedVisual)
    {
        await using var rig = await NetMoveVisibilityRig.StartAsync(Ct, combatRandom: new AlwaysLandCombatRandom());
        var victim = await rig.JoinAsync(X, Y, Z);
        var watcher = await rig.JoinAsync(X + 80, Y, Z);
        await victim.DrainAsync();
        await watcher.DrainAsync();

        var template = TestCatalogs.Game.Skills.Find(skillId)
            ?? throw new InvalidOperationException($"skill {skillId} missing from catalog");
        Assert.True(template.TryLevelData(skillLevel, out var levelData));
        Assert.Equal(expectedSlot, template.AbnormalType);
        Assert.Equal(expectedVisual, template.AbnormalVisualEffect);

        rig.World.RunOnWorldThread(() =>
        {
            victim.Entity.Abnormals.Clear();
            Assert.True(rig.World.ApplyAbnormalFromSkill(
                template, levelData, victim.Entity, force: true, durationSeconds: FixedDurationSeconds));
        });

        var victimFrames = await victim.DrainAsync();
        var watcherFrames = await watcher.DrainAsync();

        byte[] victimPayload = AssertAbnormalWire(
            victimFrames, victim.ObjectId, skillId, skillLevel, expectedSlot, expectedVisual, FixedDurationSeconds);
        byte[] watcherPayload = AssertAbnormalWire(
            watcherFrames, victim.ObjectId, skillId, skillLevel, expectedSlot, expectedVisual, FixedDurationSeconds);
        Assert.True(
            victimPayload.AsSpan().SequenceEqual(watcherPayload),
            $"self and in-AOI watcher payloads must match for skill {skillId}");

        var late = await rig.JoinAsync(X + 200, Y, Z);
        var lateFrames = late.Net.EnterFrames.Concat(await late.DrainAsync()).ToList();
        byte[] latePayload = AssertAbnormalWire(
            lateFrames, victim.ObjectId, skillId, skillLevel, expectedSlot, expectedVisual, FixedDurationSeconds);
        Assert.True(
            victimPayload.AsSpan().SequenceEqual(latePayload),
            $"AOI entrant must receive the same abnormal snapshot as live watchers for skill {skillId}");

        DebuffAbnormalWireReferencePayloads.Record(skillId, victimPayload, watcherPayload);
    }

    static byte[] AssertAbnormalWire(
        IEnumerable<PacketEnvelope> frames,
        int subjectObjectId,
        int skillId,
        int skillLevel,
        string slot,
        string visual,
        int durationSeconds)
    {
        var payloads = frames
            .Where(f => f.Opcode == NetOpcode.AbnormalStatusUpdate)
            .Select(f => f.Payload)
            .Where(p =>
            {
                var decoded = NetCodec.DecodeAbnormalStatusUpdate(p);
                return decoded.ObjectId == subjectObjectId &&
                       decoded.Effects.Any(e => e.Id == skillId);
            })
            .ToList();
        Assert.NotEmpty(payloads);
        byte[] payload = payloads[^1];

        foreach (byte[] candidate in payloads)
        {
            var decoded = NetCodec.DecodeAbnormalStatusUpdate(candidate);
            Assert.Equal(subjectObjectId, decoded.ObjectId);
            var row = Assert.Single(decoded.Effects, e => e.Id == skillId);
            Assert.Equal(Math.Max(1, skillLevel), row.Value);
            Assert.Equal(slot, row.Slot);
            Assert.Equal(visual, row.Visual);
            Assert.InRange(row.DurationSeconds, durationSeconds - 1, durationSeconds);
        }

        return payload;
    }
}

/// <summary>
/// aCis Interlude C6 crowd-control gates exercised without hand-written wire rows.
/// </summary>
public sealed class DebuffControlRulesTests
{
    const int DryadRoot = 1201;
    const int ShieldStun = 92;
    const int Sleep = 1069;
    const int Anchor = 1170;

    static async Task<(WorldBench Bench, BenchPlayer Hero)> EnterAsync()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var hero = await bench.EnterAsync(account: "debuffcc", name: "Hero", level: 25);
        return (bench, hero);
    }

    static void ApplyForced(ZoneWorld world, ZoneEntity entity, int skillId, int level)
    {
        var template = TestCatalogs.Game.Skills.Find(skillId)
            ?? throw new InvalidOperationException($"skill {skillId} missing");
        Assert.True(template.TryLevelData(level, out var data));
        Assert.True(world.ApplyAbnormalFromSkill(template, data, entity, force: true));
    }

    [Fact]
    public async Task Sleep_blocks_voluntary_movement_without_aborting_an_in_flight_cast()
    {
        var (bench, hero) = await EnterAsync();
        await using var driven = DrivenSimulation.Start(bench.World);
        long future = bench.Now().ToUnixTimeMilliseconds() + 5_000;
        hero.Player.CastingUntilMs = future;
        ApplyForced(bench.World, hero.Player, Sleep, level: 1);
        Assert.True(ZoneWorld.IsCrowdControlImmobilized(hero.Player));
        Assert.True(ZoneWorld.IsActionBlocked(hero.Player));
        Assert.Equal(0, hero.Player.Intent.AutoAttackTargetId);
        Assert.Equal(future, hero.Player.CastingUntilMs);
        Assert.Equal(
            ActionProtocol.Immobilized,
            await bench.World.ExecuteAsync(hero.Session, new MoveCommand(hero.Session.X + 200, hero.Session.Y, hero.Session.Z),
                CancellationToken.None));
    }

    [Fact]
    public async Task Root_blocks_movement_but_keeps_auto_attack_intent()
    {
        var (bench, hero) = await EnterAsync();
        await using var driven = DrivenSimulation.Start(bench.World);
        hero.Player.Intent.AutoAttackTargetId = 9;
        ApplyForced(bench.World, hero.Player, DryadRoot, level: 1);
        Assert.True(ZoneWorld.IsCrowdControlImmobilized(hero.Player));
        Assert.False(ZoneWorld.IsActionBlocked(hero.Player));
        Assert.Equal(9, hero.Player.Intent.AutoAttackTargetId);
        Assert.Equal(
            ActionProtocol.Immobilized,
            await bench.World.ExecuteAsync(hero.Session, new MoveCommand(hero.Session.X + 200, hero.Session.Y, hero.Session.Z),
                CancellationToken.None));
    }

    [Fact]
    public async Task Stun_and_paralysis_block_movement_and_skill_use()
    {
        var (bench, hero) = await EnterAsync();
        await using var driven = DrivenSimulation.Start(bench.World);
        hero.Player.Intent.AutoAttackTargetId = 9;
        hero.Player.CastingUntilMs = bench.Now().ToUnixTimeMilliseconds() + 5_000;
        hero.Player.KnownSkills[3] = 1;

        ApplyForced(bench.World, hero.Player, ShieldStun, level: 1);
        Assert.True(ZoneWorld.IsCrowdControlImmobilized(hero.Player));
        Assert.True(ZoneWorld.IsActionBlocked(hero.Player));
        Assert.Equal(0, hero.Player.Intent.AutoAttackTargetId);
        Assert.Equal(0, hero.Player.CastingUntilMs);
        Assert.Equal(
            ActionProtocol.Immobilized,
            await bench.World.ExecuteAsync(hero.Session, new MoveCommand(hero.Session.X + 200, hero.Session.Y, hero.Session.Z),
                CancellationToken.None));
        Assert.Equal(
            SkillProtocol.Muted,
            await bench.World.ExecuteAsync(hero.Session, new SkillUseCommand(3, hero.Session.ObjectId, CtrlPressed: false),
                CancellationToken.None));

        hero.Player.Abnormals.Clear();
        hero.Player.Intent.AutoAttackTargetId = 9;
        hero.Player.CastingUntilMs = bench.Now().ToUnixTimeMilliseconds() + 5_000;
        ApplyForced(bench.World, hero.Player, Anchor, level: 1);
        Assert.True(ZoneWorld.IsCrowdControlImmobilized(hero.Player));
        Assert.True(ZoneWorld.IsActionBlocked(hero.Player));
        Assert.Equal(0, hero.Player.Intent.AutoAttackTargetId);
        Assert.Equal(0, hero.Player.CastingUntilMs);
    }

    sealed class DrivenSimulation : IAsyncDisposable
    {
        readonly ZoneWorld _world;
        readonly CancellationTokenSource _shutdown = new();

        DrivenSimulation(ZoneWorld world) => _world = world;

        public static DrivenSimulation Start(ZoneWorld world)
        {
            world.DriveRegenAffinity();
            var driven = new DrivenSimulation(world);
            world.StartSimulation(driven._shutdown.Token);
            return driven;
        }

        public ValueTask DisposeAsync()
        {
            _shutdown.Cancel();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// Captures the first self/watcher payload pair per skill during integration runs — client decoder tests can import these bytes.
/// </summary>
public static class DebuffAbnormalWireReferencePayloads
{
    static readonly object Gate = new();
    static ImmutableDictionary<int, (string SelfHex, string PeerHex, string SelfBase64, string PeerBase64)> Snapshots =
        ImmutableDictionary<int, (string, string, string, string)>.Empty;

    internal static void Record(int skillId, byte[] self, byte[] peer)
    {
        lock (Gate)
        {
            if (Snapshots.ContainsKey(skillId))
                return;
            Snapshots = Snapshots.Add(skillId, (
                Convert.ToHexString(self),
                Convert.ToHexString(peer),
                Convert.ToBase64String(self),
                Convert.ToBase64String(peer)));
            if (string.Equals(Environment.GetEnvironmentVariable("FINEAGE_DUMP_DEBUFF_WIRE"), "1", StringComparison.Ordinal))
                TryWriteFixtureFile();
        }
    }

    static void TryWriteFixtureFile()
    {
        if (Snapshots.Count < 7)
            return;
        var lines = new List<string> { "{" };
        foreach (var (skillId, row) in Snapshots.OrderBy(kv => kv.Key))
        {
            lines.Add($"  \"{skillId}\": {{");
            lines.Add($"    \"selfHex\": \"{row.SelfHex}\",");
            lines.Add($"    \"peerHex\": \"{row.PeerHex}\",");
            lines.Add($"    \"selfBase64\": \"{row.SelfBase64}\",");
            lines.Add($"    \"peerBase64\": \"{row.PeerBase64}\"");
            lines.Add("  },");
        }

        if (lines[^1].EndsWith(','))
            lines[^1] = lines[^1][..^1];
        lines.Add("}");
        string path = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..",
            "Fixtures", "debuff-abnormal-wire-reference.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join('\n', lines));
    }

    public static IReadOnlyDictionary<int, (string SelfHex, string PeerHex, string SelfBase64, string PeerBase64)> All
    {
        get { lock (Gate) return Snapshots; }
    }
}
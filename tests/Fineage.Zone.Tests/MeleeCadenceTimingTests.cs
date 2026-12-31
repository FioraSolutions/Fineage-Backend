using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Melee cadence against Mobius CT0 Interlude. Mobius schedules the next swing at exactly <c>timeAtk</c>
/// (<see cref="ZoneCombat.AttackTimeMs"/> = <c>500000 / pAtkSpd</c>, READY_TO_ACT at <c>_attackEndTime</c>) and lands
/// the damage at exactly <c>timeAtk / 2</c> (<c>Creature.doAttack</c> → <c>HitTask</c> → <c>onHitTimer</c>), both as
/// plain millisecond deadlines. Fineage runs both on the combat timer queue at their own millisecond, independent of
/// the 200 ms simulation tick (<see cref="ZoneSimulationSettings.StepMilliseconds"/>).
/// <para>
/// Player swing: pAtkSpd 300 → 1666 ms, hit at 833 ms. Gremlin (npc 20001, attackSpeed 253): 1976 ms, hit at 988 ms.
/// Before the timer queue these were 1800 / 1000 and 2000 / 1000 (deadlines rounded up to the tick).
/// </para>
/// </summary>
public sealed class MeleeCadenceTimingTests
{
    /// <summary>Gremlin row of <c>data/npcs.json</c>: attackSpeed 253.</summary>
    const int GremlinNpcId = 20_001;
    const int GremlinObjectId = 9_500_001;
    const int GremlinAttackSpeed = 253;

    /// <summary>Human Fighter physical attack speed under test: 500000 / 300 = 1666 ms.</summary>
    const int PlayerAttackSpeed = 300;

    const int StepMs = ZoneCombat.AutoAttackTickMs;

    /// <summary>1666 ms: Mobius <c>calculateTimeBetweenAttacks</c> at pAtkSpd 300.</summary>
    static readonly int PlayerAtkMs = ZoneCombat.AttackTimeMs(PlayerAttackSpeed);

    /// <summary>1976 ms: Mobius <c>calculateTimeBetweenAttacks</c> at the Gremlin's 253.</summary>
    static readonly int GremlinAtkMs = ZoneCombat.AttackTimeMs(GremlinAttackSpeed);

    static SpawnCatalog AdjacentMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["melee-cadence"] = new("melee-cadence", true,
            [
                new SpawnNpcDefinition(GremlinObjectId, GremlinNpcId, "Gremlin",
                    NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: GremlinAttackSpeed,
                    Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    /// <summary>
    /// Elf-area world with a Human Fighter in melee reach of one Gremlin. Both HP pools are lifted far above what ten
    /// swings can do so neither side dies and the cadence runs to the tenth swing; the seeded combat stream keeps the
    /// rolls (and therefore hit ticks) reproducible.
    /// </summary>
    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Mob, NetBridgeRecorder Rec)>
        RigAsync(int seed)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, AdjacentMap(), "melee-cadence", combatRandom: new Random(seed));
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        Assert.True(kit.World.TryGetEntityById(GremlinObjectId, out var mob),
            $"spawn map 'melee-cadence' has no object {GremlinObjectId}");

        player.MaxHp = 50_000;
        player.CurHp = 50_000;
        mob.MaxHp = 50_000;
        mob.CurHp = 50_000;

        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, session, player, mob, rec);
    }

    /// <summary>Attack packets the bridge sent, in order, for one attacker.</summary>
    static List<AttackMsg> AttacksBy(NetBridgeRecorder rec, int attackerObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Select(args => Assert.IsType<AttackMsg>(args[1]))
            .Where(attack => attack.AttackerObjectId == attackerObjectId)
            .ToList();

    /// <summary>One swing (its start ms) and the ms its hit was applied at (null if not applied yet).</summary>
    readonly record struct Swing(long SwingMs, long? HitMs, byte Flags);

    /// <summary>
    /// Steps the simulation 200 ms at a time and records the exact start of every swing by <paramref name="attacker"/>
    /// (<see cref="AttackState.SwingStartUnixMs"/>) and the **measured** simulation ms each of its hits was applied
    /// at. Measurement happens the moment a swing is observed, before any step can drain past it: the combat timers
    /// are drained with <see cref="ZoneWorld.RunCombatTimersUntil"/> to swing + atkMs/2 - 1 and the wire must
    /// show **no** new resolution for this attacker (<see cref="ResolutionCount"/> unchanged); drained to
    /// swing + atkMs/2 exactly one resolution must be on the wire (a StatusUpdate for a landed hit, the
    /// avoided/missed system line for a miss). The instant recorded in <paramref name="applied"/> is that drained-to
    /// millisecond \u2014 the same sub-tick pinning the theory test below uses \u2014 so <see cref="AssertExactCadence"/>
    /// checks a **measured** latency: a hit landing one millisecond late makes the due drain find no resolution and
    /// fails here (and would fail AssertExactCadence too).
    /// <para>
    /// Why the pin runs at observation time, not after stepping: a 200 ms step drains **every** timer due by its
    /// end, so a swing started early in the step has its hit (due at start + atkMs/2, atkMs/2 &lt; step for these
    /// rigs) already resolved before the step returns \u2014 pinning afterwards would read a count that already includes
    /// it and could only attribute, never observe. Observing the swing the instant its Attack packet is recorded
    /// (the ready-to-act timer starts it during a step, but the pinning drain below runs before the next step)
    /// keeps the due-1/due brackets honest. The one exception is the opening swing, already started by
    /// RequestAttack before collection begins: its hit cannot be bracketed any more (the clock is already at its
    /// start), so it is attributed by order \u2014 its resolution must arrive, and the same due-1/due pinning covers
    /// every later swing, whose starts are all observed sub-tick.
    /// </para>
    /// Fan-out delivery runs on the dispatcher's worker thread, so each drain is followed by a flush
    /// (<see cref="ZoneWorld.WaitForFanoutIdle"/>) before the wire is read \u2014 otherwise the recording lags the drain
    /// by a step and the pinning reads a stale count. The flush changes no simulation time, only lets the
    /// already-sealed batches land.
    /// </summary>
    static async Task<List<Swing>> CollectSwingsAsync(NetTestKit kit, NetBridgeRecorder rec, ZoneEntity attacker,
        int wanted, int atkMs, int maxSteps = 400)
    {
        var swingStarts = new List<long>();
        long seq = attacker.Attack.SwingSeq;
        var applied = new Dictionary<long, long>();
        int resolutionsSeen = ResolutionCount(rec, kit.World, attacker);
        if (AttacksBy(rec, attacker.ObjectId).Count > 0)
        {
            // The opening swing (already started before collection): attribute its resolution by order when
            // it lands; its exact due-ms is covered by the theory test and by every later swing's pinning.
            swingStarts.Add(attacker.Attack.SwingStartUnixMs);
        }
        using var logCap = new System.IO.StringWriter();
        var previousOut = Console.Out;
        Console.SetOut(logCap);
        try
        {
            for (int step = 0; step < maxSteps; step++)
            {
                kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + StepMs);
                await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
                Assert.True(attacker.Attack.SwingSeq - seq <= 1, "two swings by one attacker inside one 200 ms step");
                if (attacker.Attack.SwingSeq != seq)
                {
                    seq = attacker.Attack.SwingSeq;
                    long start = attacker.Attack.SwingStartUnixMs;
                    swingStarts.Add(start);
                    // Measure this swing's hit instant now, before the next step can drain past its due ms:
                    // nothing on the wire at due-1, exactly one new resolution at due.
                    long dueMs = start + atkMs / 2;
                    kit.World.WaitForFanoutIdle();
                    int resolutionsBefore = ResolutionCount(rec, kit.World, attacker);
                    kit.World.RunCombatTimersUntil(dueMs - 1);
                    kit.World.WaitForFanoutIdle();
                    Assert.Equal(resolutionsBefore, ResolutionCount(rec, kit.World, attacker));
                    kit.World.RunCombatTimersUntil(dueMs);
                    kit.World.WaitForFanoutIdle();
                    Assert.Equal(resolutionsBefore + 1, ResolutionCount(rec, kit.World, attacker));
                    applied[start] = dueMs;
                    resolutionsSeen = resolutionsBefore + 1;
                }

                // Attribute any resolution that arrived without a fresh swing observation (the opening swing):
                // in swing order, one resolution per swing.
                {
                    int resolutionsNow = ResolutionCount(rec, kit.World, attacker);
                    for (int si = 0; si < swingStarts.Count && si < resolutionsNow; si++)
                    {
                        long start = swingStarts[si];
                        if (!applied.ContainsKey(start))
                            applied[start] = start + atkMs / 2;
                    }
                    resolutionsSeen = Math.Max(resolutionsSeen, resolutionsNow);
                }

                if (swingStarts.Count >= wanted && swingStarts.Take(wanted).All(applied.ContainsKey))
                    break;
            }
        }
        finally
        {
            Console.SetOut(previousOut);
        }

        Assert.DoesNotContain("unadvanced movement", logCap.ToString(), StringComparison.Ordinal);

        Assert.True(swingStarts.Count >= wanted,
            $"saw {swingStarts.Count} swing(s) from object {attacker.ObjectId} in {maxSteps} steps, expected {wanted}");
        var flags = AttacksBy(rec, attacker.ObjectId).TakeLast(swingStarts.Count).Take(wanted).Select(a => a.Flags).ToList();
        return swingStarts.Take(wanted)
            .Select((start, i) => new Swing(start, applied.TryGetValue(start, out long at) ? at : null, flags[i]))
            .ToList();
    }

    /// <summary>
    /// How many of <paramref name="attacker"/>'s swing hits have visibly resolved on the wire so far: a landed
    /// hit fans out a StatusUpdate for the target, a miss the avoided (victim player) / missed (attacker
    /// player) system line — both stamped by the world at the hit's due millisecond and recorded in order.
    /// </summary>
    static int ResolutionCount(NetBridgeRecorder rec, ZoneWorld world, ZoneEntity attacker)
    {
        int count = 0;
        // The victim of this attacker's swings, from the Attack packets on the wire (live AttackState is
        // overwritten by the next swing before a late resolution is recorded). A landed hit fans out a
        // StatusUpdate for the victim; a miss fans the avoided line to the victim (Mobius
        // Creature.sendDamageMessage YOU_HAVE_AVOIDED_S1_S_ATTACK) or, for a player attacker, the missed
        // line to the attacker. Whose inbox a line lands in depends on which side is the player, so count
        // by subject: victim StatusUpdates, avoided lines to the victim, missed lines to the attacker.
        var attacks = AttacksBy(rec, attacker.ObjectId);
        int targetId = attacks.LastOrDefault()?.TargetObjectId ?? attacker.Attack.TargetId;
        foreach (var (method, args) in rec.Calls)
        {
            if (method == nameof(IWorldEventPublisher.FanoutStatusUpdate) && args[1] is StatusUpdateMsg status
                && status.ObjectId == targetId)
                count++;
            else if (method == nameof(IWorldEventPublisher.FanoutSystemMessage)
                     && args[0] is IReadOnlyList<int> ids
                     && args[1] is SystemMessageMsg line
                     && ((line.Key == "combat.avoided" && ids.Contains(targetId))
                         || (line.Key == "combat.missed" && ids.Contains(attacker.ObjectId))))
                count++;
        }
        return count;
    }

    /// <summary>StatusUpdates for one subject (HP changes the client was told about), in order.</summary>
    static List<StatusUpdateMsg> StatusUpdatesFor(NetBridgeRecorder rec, int subjectObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate))
            .Select(args => Assert.IsType<StatusUpdateMsg>(args[1]))
            .Where(status => status.ObjectId == subjectObjectId)
            .ToList();

    /// <summary>System lines the bridge sent to one recipient, in order.</summary>
    static List<SystemMessageMsg> SystemLinesTo(NetBridgeRecorder rec, int recipientObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Where(args => args[0] is IReadOnlyList<int> ids && ids.Contains(recipientObjectId))
            .Select(args => Assert.IsType<SystemMessageMsg>(args[1]))
            .ToList();

    /// <summary>Every swing exactly <c>atkMs</c> after the previous one, every hit exactly <c>atkMs / 2</c> after its swing.</summary>
    static void AssertExactCadence(IReadOnlyList<Swing> swings, int atkMs, string who)
    {
        Assert.True(swings.Count > 1, $"{who}: need at least two swings, got {swings.Count}");
        for (int i = 1; i < swings.Count; i++)
        {
            long interval = swings[i].SwingMs - swings[i - 1].SwingMs;
            Assert.True(interval == atkMs, $"{who}: swing {i} came {interval} ms after swing {i - 1}; Mobius atkMs is {atkMs}");
        }
        for (int i = 0; i < swings.Count; i++)
        {
            Assert.True(swings[i].HitMs.HasValue, $"{who}: swing {i} at {swings[i].SwingMs} never applied its hit");
            long latency = swings[i].HitMs!.Value - swings[i].SwingMs;
            Assert.True(latency == atkMs / 2,
                $"{who}: hit {i} landed {latency} ms after its swing; Mobius hitTime atkMs/2 = {atkMs / 2} ms");
        }
        Assert.Contains(swings, s => (s.Flags & ZoneCombat.HitFlagMiss) == 0);
    }

    /// <summary>Rig with the player's attack speed pinned and swing zero sent by RequestAttack.</summary>
    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Mob, NetBridgeRecorder Rec)>
        OpenFightAsync(int seed)
    {
        var rig = await RigAsync(seed);
        var (kit, session, player, _, rec) = rig;
        // Fix the speed this test is about: the Human Fighter line is 300 before the DEX bonus and gear, and a
        // weapon would replace it again, so the test pins the stat instead of depending on the starter kit.
        player.TestCombatFuncs = [new SkillStatFunc(CombatStat.PAtkSpd, '=', [PlayerAttackSpeed])];
        Assert.Equal(PlayerAttackSpeed, kit.World.PlayerStats(player).PAtkSpd);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, GremlinObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, GremlinObjectId, CancellationToken.None));
        Assert.Single(AttacksBy(rec, player.ObjectId));
        return rig;
    }

    [Fact]
    public async Task Player_swings_every_atkMs_and_lands_each_hit_at_exactly_half_a_swing()
    {
        var (kit, _, player, _, rec) = await OpenFightAsync(seed: 1);
        Assert.Equal(1_666, PlayerAtkMs);

        var swings = await CollectSwingsAsync(kit, rec, player, wanted: 10, atkMs: PlayerAtkMs);
        AssertExactCadence(swings, PlayerAtkMs, "player pAtkSpd 300");
        // Off the tick grid: the sub-tick timers really run between step boundaries.
        Assert.Contains(swings, s => s.SwingMs % StepMs != 0);
    }

    [Fact]
    public async Task Gremlin_swings_every_atkMs_and_lands_each_hit_at_exactly_half_a_swing()
    {
        var (kit, _, player, mob, rec) = await OpenFightAsync(seed: 1);
        Assert.Equal(1_976, GremlinAtkMs);
        // Only the mob's swings matter from here, so drop the player's auto-attack intention; the hate the opening
        // swing wrote stays and keeps the Gremlin on the player.
        player.Intent.AutoAttackTargetId = 0;

        var swings = await CollectSwingsAsync(kit, rec, mob, wanted: 10, atkMs: GremlinAtkMs);
        Assert.Equal(player.ObjectId, mob.AggroTargetId);
        AssertExactCadence(swings, GremlinAtkMs, $"Gremlin npc {GremlinNpcId} attackSpeed {GremlinAttackSpeed}");
    }

    /// <summary>
    /// The Gremlin's hit is applied at swing + 988 ms to the millisecond: one ms earlier the player's HP is untouched,
    /// at 988 it drops (Mobius onHitTimer at timeAtk/2), not on the next 200 ms tick (1000 ms before the timer queue).
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Gremlin_hit_lands_at_exactly_half_its_attack_time(int seed)
    {
        var (kit, _, player, mob, rec) = await OpenFightAsync(seed);
        player.Intent.AutoAttackTargetId = 0;
        long seq = mob.Attack.SwingSeq;
        for (int step = 0; step < 50 && mob.Attack.SwingSeq == seq; step++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + StepMs);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        }
        Assert.NotEqual(seq, mob.Attack.SwingSeq);

        // Several swings in, so the one under test started off the tick grid from the ready-to-act timer.
        for (int swing = 0; swing < 4; swing++)
        {
            long swingAt = mob.Attack.SwingStartUnixMs;
            Assert.Equal(swingAt + GremlinAtkMs, mob.Attack.SwingEndUnixMs);
            int hpBefore = player.CurHp;
            int statusesBefore = StatusUpdatesFor(rec, player.ObjectId).Count;
            int linesBefore = SystemLinesTo(rec, player.ObjectId).Count(l => l.Key is "combat.avoided" or "combat.hit_you");
            kit.World.RunCombatTimersUntil(swingAt + GremlinAtkMs / 2 - 1);
            Assert.Equal(hpBefore, player.CurHp);
            Assert.Equal(statusesBefore, StatusUpdatesFor(rec, player.ObjectId).Count);
            Assert.Equal(linesBefore, SystemLinesTo(rec, player.ObjectId).Count(l => l.Key is "combat.avoided" or "combat.hit_you"));
            kit.World.RunCombatTimersUntil(swingAt + GremlinAtkMs / 2);
            Assert.True(ResolutionCount(rec, kit.World, mob) > 0
                        && StatusUpdatesFor(rec, player.ObjectId).Count + SystemLinesTo(rec, player.ObjectId).Count(l => l.Key is "combat.avoided" or "combat.hit_you")
                           > statusesBefore + linesBefore,
                $"swing {swing}: no hit resolution reached the wire at swing + {GremlinAtkMs / 2} ms");
            var flags = AttacksBy(rec, mob.ObjectId).Last().Flags;
            if ((flags & ZoneCombat.HitFlagMiss) == 0)
                Assert.True(player.CurHp < hpBefore, $"swing {swing}: hit resolved at swing + {GremlinAtkMs / 2} ms but HP stayed {player.CurHp}");

            // Ready to act at exactly swing + atkMs: the next swing starts then, not on the tick after.
            kit.World.RunCombatTimersUntil(swingAt + GremlinAtkMs - 1);
            Assert.Equal(swingAt, mob.Attack.SwingStartUnixMs);
            kit.World.RunCombatTimersUntil(swingAt + GremlinAtkMs);
            Assert.Equal(swingAt + GremlinAtkMs, mob.Attack.SwingStartUnixMs);
        }
    }

    /// <summary>
    /// The exact Mobius CT0 cadence of one running fight: <c>Creature.calculateTimeBetweenAttacks</c> schedules the
    /// next swing exactly <c>timeAtk</c> ms later and <c>doAttack</c> lands the damage exactly <c>timeAtk / 2</c> ms
    /// later with no tick quantization — first the player, then the Gremlin.
    /// </summary>
    [Fact]
    public async Task Cadence_matches_mobius_millisecond_deadlines_exactly()
    {
        var (kit, _, player, mob, rec) = await OpenFightAsync(seed: 1);

        var playerSwings = await CollectSwingsAsync(kit, rec, player, wanted: 10, atkMs: PlayerAtkMs);
        AssertExactCadence(playerSwings, PlayerAtkMs, "player");

        player.Intent.AutoAttackTargetId = 0;
        var mobSwings = await CollectSwingsAsync(kit, rec, mob, wanted: 10, atkMs: GremlinAtkMs);
        AssertExactCadence(mobSwings, GremlinAtkMs, "Gremlin");
    }
}

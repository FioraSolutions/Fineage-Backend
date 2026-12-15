using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius NPC shot cycle. <c>Npc.rechargeShots</c> (<c>Npc.java:1539-1580</c>) rolls <c>Rnd.get(100) &gt; chance</c>
/// against the stock and sets the SOULSHOTS bit; <c>Creature.doAttack</c> builds the swing with that charge and clears it
/// only "if we didn't miss the hit" (<c>Creature.java:1146</c>); <c>onHitTimer</c> calls <c>rechargeShots(true, false)</c>
/// at hit time, hit or miss (<c>Creature.java:4996-4998</c>). A missed swing therefore keeps its shot.
/// </summary>
public sealed class NpcShotChargeParityTests
{
    const int MobObjectId = 9_600_101;
    const int GremlinNpcId = 20_001;

    sealed class Always(int value) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(value, 0, Math.Max(0, maxValue - 1));
        public override int Next(int minValue, int maxValue) => Math.Clamp(value, minValue, maxValue - 1);
    }

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["npc-shots"] = new("npc-shots", true,
            [
                new SpawnNpcDefinition(MobObjectId, GremlinNpcId, "Gremlin",
                    NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneEntity Player, ZoneEntity Mob, NetBridgeRecorder Rec)> OpenAsync(Random rolls)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(), "npc-shots", combatRandom: rolls);
        var (_, player) = await kit.EnterAsync(classId: 0, race: 0);
        Assert.True(kit.World.TryGetEntityById(MobObjectId, out var mob));
        player.MaxHp = 50_000;
        player.CurHp = 50_000;
        Assert.True(mob.PAtk > 0, "the swing must go through the rolled melee path");
        mob.NpcSoulShotLeft = 5;
        mob.NpcSoulShotChance = 100;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        rec.Calls.Clear();
        return (kit, player, mob, rec);
    }

    static void Swing(NetTestKit kit, ZoneEntity mob, ZoneEntity player, long now)
    {
        kit.World.NpcMeleeSwingForTest(mob, player, now);
        kit.World.RunCombatTimersUntilForTest(now + ZoneCombat.AttackTimeMs(253) / 2 + 1);
    }

    /// <summary>System lines the bridge sent to one recipient, in order.</summary>
    static List<SystemMessageMsg> SystemLinesTo(NetBridgeRecorder rec, int recipientObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Where(args => args[0] is IReadOnlyList<int> ids && ids.Contains(recipientObjectId))
            .Select(args => Assert.IsType<SystemMessageMsg>(args[1]))
            .ToList();

    /// <summary>StatusUpdates for one subject (HP changes the client was told about), in order.</summary>
    static List<StatusUpdateMsg> StatusUpdatesFor(NetBridgeRecorder rec, int subjectObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutStatusUpdate))
            .Select(args => Assert.IsType<StatusUpdateMsg>(args[1]))
            .Where(status => status.ObjectId == subjectObjectId)
            .ToList();

    [Fact]
    public async Task Missed_swing_keeps_the_charge_and_the_hit_timer_recharges()
    {
        var (kit, player, mob, rec) = await OpenAsync(new Always(999));
        mob.NpcSoulshotCharged = true;
        long now = kit.Now.ToUnixTimeMilliseconds();

        Swing(kit, mob, player, now);

        // The swing resolved as a miss the victim can see: "avoided" line to the player, no StatusUpdate
        // (a miss changes no HP), so nothing was applied — the charge survives as Mobius keeps it.
        Assert.Contains(SystemLinesTo(rec, player.ObjectId), l => l.Key == "combat.avoided");
        Assert.Empty(StatusUpdatesFor(rec, player.ObjectId));
        Assert.Equal(50_000, player.CurHp);
        Assert.True(mob.NpcSoulshotCharged, "a miss keeps the shot (doAttack discharges only if hitted)");
        // onHitTimer → rechargeShots(true, false): Rnd.get(100)=99 > 100 is false, so one more shot is spent (no charged check).
        Assert.Equal(4, mob.NpcSoulShotLeft);
    }

    [Fact]
    public async Task Landed_swing_discharges_and_the_hit_timer_charges_the_next_swing()
    {
        var (kit, player, mob, rec) = await OpenAsync(new Always(0));
        mob.NpcSoulshotCharged = true;
        long now = kit.Now.ToUnixTimeMilliseconds();
        kit.World.NpcMeleeSwingForTest(mob, player, now);

        Assert.False(mob.NpcSoulshotCharged, "a landed swing spends the shot at the swing");
        Assert.Equal(5, mob.NpcSoulShotLeft);

        kit.World.RunCombatTimersUntilForTest(now + ZoneCombat.AttackTimeMs(253) / 2 + 1);
        var status = Assert.Single(StatusUpdatesFor(rec, player.ObjectId));
        Assert.Contains(InterludeStatus.CurHp, status.AttributeIds);
        Assert.True(player.CurHp < 50_000);
        Assert.True(mob.NpcSoulshotCharged);
        Assert.Equal(4, mob.NpcSoulShotLeft);
    }

    [Fact]
    public async Task Uncharged_npc_swings_without_a_shot()
    {
        var (kit, player, mob, _) = await OpenAsync(new Always(0));
        long now = kit.Now.ToUnixTimeMilliseconds();
        kit.World.NpcMeleeSwingForTest(mob, player, now);

        Assert.False(mob.NpcSoulshotCharged);
        Assert.Equal(5, mob.NpcSoulShotLeft);
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public async Task Recharge_roll_uses_strictly_greater_than_chance(int roll, bool charged)
    {
        var (kit, _, mob, _) = await OpenAsync(new Always(roll));
        mob.NpcSoulShotChance = 30;

        kit.World.NpcRechargeShotsForTest(mob, physical: true, magic: false);

        Assert.Equal(charged, mob.NpcSoulshotCharged);
        Assert.Equal(charged ? 4 : 5, mob.NpcSoulShotLeft);
    }

    [Fact]
    public async Task Empty_soulshot_stock_returns_before_the_spiritshot_roll()
    {
        var (kit, _, mob, _) = await OpenAsync(new Always(0));
        mob.NpcSoulShotLeft = 0;
        mob.NpcSpiritShotLeft = 3;
        mob.NpcSpiritShotChance = 100;

        kit.World.NpcRechargeShotsForTest(mob, physical: true, magic: true);
        Assert.False(mob.NpcSpiritshotCharged);
        Assert.Equal(3, mob.NpcSpiritShotLeft);

        kit.World.NpcRechargeShotsForTest(mob, physical: false, magic: true);
        Assert.True(mob.NpcSpiritshotCharged);
        Assert.Equal(2, mob.NpcSpiritShotLeft);
    }
}

using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>RandomAnimationTaskManager</c> / <c>NpcClick</c> parity for Fineage#2501:
/// no idle <c>SocialAction</c> while moving; walking folk stop and face the player when the chat opens.
/// </summary>
public sealed class NpcRandomAnimationAndTalkTests
{
    [Fact]
    public void Random_animation_rules_reject_moving_in_combat_or_disabled_npc()
    {
        long now = 1_000_000;
        var folk = new ZoneEntity { Kind = ZoneEntityKind.Npc, NpcType = "Folk", RandomAnimationEnabled = true, CurHp = 100 };
        Assert.True(NpcRandomAnimationRules.HasRandomAnimation(folk));

        folk.MoveActive = true;
        Assert.False(NpcRandomAnimationRules.CanPlay(folk, now));

        folk.MoveActive = false;
        folk.AggroTargetId = 42;
        Assert.False(NpcRandomAnimationRules.CanPlay(folk, now));

        folk.AggroTargetId = 0;
        folk.CastingUntilMs = now + 500;
        Assert.False(NpcRandomAnimationRules.CanPlay(folk, now));

        folk.CastingUntilMs = 0;
        Assert.True(NpcRandomAnimationRules.CanPlay(folk, now));
    }

    [Fact]
    public async Task Idle_random_social_is_not_broadcast_while_npc_is_moving()
    {
        const int objectId = 9_401_099;
        var spawns = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["folk_idle"] = new("folk_idle", true,
            [
                new SpawnNpcDefinition(objectId, 30370, "Nerupa", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    Attackable: false, MaxHp: 1000, RunSpeed: 120f, WalkSpeed: 50f,
                    RespawnDelaySeconds: 60, RespawnRandomSeconds: 0, Title: "", NpcType: "Folk", Level: 70)
            ])
        });

        var clock = new MutableClock { Now = ManualSimulationDriver.FixedStartUtc };
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, spawns, "folk_idle", clock: () => clock.Now);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        _ = await kit.EnterAsync();
        kit.World.StepSimulationRawForTests();

        Assert.True(kit.World.TryGetEntityById(objectId, out var npc));
        kit.World.SyncRandomAnimationTrack(npc!);
        npc.NextRandomAnimationMs = 0;
        npc.MoveActive = true;

        clock.Now = clock.Now.AddSeconds(1.1);
        kit.World.TickNpcRandomAnimationsForTests(clock.Now.ToUnixTimeMilliseconds());
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutSocialAction)));
    }

    [Fact]
    public async Task Stationary_folk_in_active_region_can_emit_idle_random_social()
    {
        const int objectId = 9_401_100;
        var spawns = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["folk_idle2"] = new("folk_idle2", true,
            [
                new SpawnNpcDefinition(objectId, 30370, "Nerupa", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    Attackable: false, MaxHp: 1000, RunSpeed: 120f, WalkSpeed: 50f,
                    RespawnDelaySeconds: 60, RespawnRandomSeconds: 0, Title: "", NpcType: "Folk", Level: 70)
            ])
        });

        var clock = new MutableClock { Now = ManualSimulationDriver.FixedStartUtc };
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, spawns, "folk_idle2", clock: () => clock.Now);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        _ = await kit.EnterAsync();
        kit.World.StepSimulationRawForTests();

        Assert.True(kit.World.TryGetEntityById(objectId, out var npc));
        npc!.NextRandomAnimationMs = 0;
        kit.World.SyncRandomAnimationTrack(npc);
        Assert.Equal(1, kit.World.ActiveSetCounts.RandomAnimation);

        long now = clock.Now.ToUnixTimeMilliseconds();
        Assert.True(kit.World.CanNpcRandomAnimationForTests(npc, now));
        kit.World.TryNpcIdleRandomSocialForTests(npc, now);

        var social = Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutSocialAction)));
        var actionId = (SocialActionId)social[2]!;
        Assert.InRange(actionId.Value, 2, 3);
        Assert.Equal(objectId, (int)social[1]!);
    }

    [Fact]
    public async Task Talking_to_walking_folk_stops_patrol_and_faces_player()
    {
        const int objectId = 9_301_357;
        const int talkX = -81920;
        const int talkY = 243892;
        const int talkZ = -3714;
        var spawns = SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["folk_talk"] = new("folk_talk", true,
            [
                new SpawnNpcDefinition(objectId, 31356, "Remy", talkX, talkY, talkZ, 0,
                    Attackable: false, MaxHp: 1000, RunSpeed: 120f, WalkSpeed: 50f,
                    RespawnDelaySeconds: 60, RespawnRandomSeconds: 0, Title: "", NpcType: "Folk", Level: 70)
            ])
        });

        var clock = new MutableClock { Now = ManualSimulationDriver.FixedStartUtc };
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, spawns, "folk_talk", clock: () => clock.Now);
        var who = kit.Create(x: talkX + 40, y: talkY, z: talkZ);
        var (session, player) = await kit.EnterAsync(who);

        Assert.True(kit.World.TryGetEntityById(objectId, out var npc));
        var driver = new ManualSimulationDriver(kit.World, clock);

        for (int i = 0; i < 40 && !npc!.MoveActive; i++)
            driver.Step(1);
        Assert.True(npc.MoveActive);

        string? err = await kit.World.TryNpcTalkAsync(session, objectId, CancellationToken.None);
        Assert.Null(err);
        Assert.False(npc.MoveActive);
        Assert.True(npc.WalkingSuspendedForTalk);

        int expectedNpcHeading = ZoneCombat.HeadingFrom(npc.X, npc.Y, player.X, player.Y);
        Assert.Equal(expectedNpcHeading, npc.Heading);
    }
}
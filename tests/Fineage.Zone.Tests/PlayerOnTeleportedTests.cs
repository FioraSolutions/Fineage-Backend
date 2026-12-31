using System.Reflection;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Security;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class PlayerOnTeleportedTests
{
    const int SilentMove = 221;
    const int WindStrike = 1177;
    const int SummonKat = 1111;
    const int AttackMob = 9_401_598;
    const int Stem = 1864;

    static SpawnCatalog GremlinNearElf(int objectId, int offsetX) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["tp-parity"] = new("tp-parity", true,
            [
                new SpawnNpcDefinition(objectId, 900_101, "Gremlin", NetTestKit.ElfX + offsetX, NetTestKit.ElfY,
                    NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 5, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true),
            ])
        });

    static async Task<(NetTestKit Kit, NetBridgeRecorder Rec, ZoneSession Session, ZoneEntity Player)> EnterWithBridgeAsync(
        int level = 40, int spawnProtectionSeconds = 0, ZoneAdminPolicy? adminPolicy = null)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            playerSpawnProtectionSeconds: spawnProtectionSeconds, adminPolicy: adminPolicy);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 7, level: level);
        session.AwaitClientAppearingAfterTeleport = true;
        return (kit, rec, session, player);
    }

    static void InvokeRelocate(ZoneWorld world, ZoneEntity player, int x, int y, int z, bool netTeleport = true)
    {
        var relocate = typeof(ZoneWorld).GetMethod("Relocate", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(relocate);
        relocate.Invoke(world, [player, x, y, z, (int?)null, true, (int?)null, netTeleport]);
    }

    static bool TryDetach(ZoneWorld world, ZoneSession session)
    {
        var detach = typeof(ZoneWorld).GetMethod("TryDetachPlayer", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(detach);
        object?[] args = [session, false, null!, null!];
        return (bool)detach.Invoke(world, args)!;
    }

    [Fact]
    public async Task Relocate_aborts_running_attack_and_cast_intent()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, GremlinNearElf(AttackMob, 50), "tp-parity");
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 7, level: 40);
        Assert.True(kit.World.TryGetEntityById(AttackMob, out var mob));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, mob.ObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, mob.ObjectId, CancellationToken.None, forced: true));
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.True(player.Intent.AutoAttackTargetId > 0 || player.Attack.IsAttackingNow(now));

        InvokeRelocate(kit.World, player, player.X + 300, player.Y, player.Z);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.False(player.Attack.IsAttackingNow(kit.Now.ToUnixTimeMilliseconds()));
        Assert.Equal(0, session.SelectedTargetId);
    }

    [Fact]
    public async Task Relocate_with_net_defers_summon_and_sets_pending()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        int originX = player.X, originY = player.Y;
        var summon = kit.World.SpawnServitor(player, SummonKat, 1)!;
        int summonX = summon.X, summonY = summon.Y;

        InvokeRelocate(kit.World, player, originX + 500, originY + 500, player.Z);

        Assert.True(player.ClientTeleportPending);
        Assert.Equal(originX + 500, player.X);
        Assert.Equal(summonX, summon.X);
        Assert.Equal(summonY, summon.Y);
        _ = session;
    }

    [Fact]
    public async Task Appearing_completes_onTeleported_toggles_and_moves_summon()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        player.KnownSkills[SilentMove] = 1;
        Assert.Null(await kit.World.TrySkillUseAsync(session, SilentMove, 0, CancellationToken.None));
        var summon = kit.World.SpawnServitor(player, SummonKat, 1)!;
        int destX = player.X + 400, destY = player.Y + 400;

        InvokeRelocate(kit.World, player, destX, destY, player.Z);
        Assert.True(player.ClientTeleportPending);

        kit.World.CompletePlayerTeleportIfPending(player, "appearing");
        Assert.False(player.ClientTeleportPending);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == SilentMove);
        Assert.Equal(destX, summon.X);
        Assert.Equal(destY, summon.Y);
    }

    [Fact]
    public async Task Fifteen_second_timeout_completes_pending_without_Appearing()
    {
        var (kit, _, _, player) = await EnterWithBridgeAsync();
        player.KnownSkills[SilentMove] = 1;
        InvokeRelocate(kit.World, player, player.X + 100, player.Y, player.Z);
        Assert.True(player.ClientTeleportPending);

        kit.AdvanceToTickCovering(
            kit.Now.ToUnixTimeMilliseconds() + ZonePlayerSpawnSettings.ClientTeleportPendingTimeoutMs + 1);
        kit.World.StepSimulationWithoutEconomyWait();

        Assert.False(player.ClientTeleportPending);
    }

    [Fact]
    public async Task Actions_refused_while_client_teleport_pending()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        InvokeRelocate(kit.World, player, player.X + 80, player.Y, player.Z);

        Assert.Equal(ActionProtocol.TeleportPending,
            await kit.World.TryAttackAsync(session, session.ObjectId, CancellationToken.None, forced: true));
        Assert.Equal(ActionProtocol.TeleportPending,
            await kit.World.TrySkillUseAsync(session, WindStrike, 0, CancellationToken.None));
        Assert.Equal(ActionProtocol.TeleportPending,
            await kit.World.TryMoveAsync(session, player.X + 10, player.Y, player.Z, CancellationToken.None));
    }

    [Fact]
    public async Task Debuff_does_not_land_while_client_teleport_pending()
    {
        var (kit, _, _, player) = await EnterWithBridgeAsync();
        long now = kit.Now.ToUnixTimeMilliseconds();
        var template = kit.Game.Skills.Find(1206); // Wind Shackle (debuff)
        Assert.NotNull(template);
        Assert.True(template.TryLevelData(1, out var levelData));

        InvokeRelocate(kit.World, player, player.X + 50, player.Y, player.Z);
        Assert.True(player.ClientTeleportPending);

        bool applied = kit.World.TestApplyAbnormalFromSkill(template, levelData, player, now, player, force: false);
        Assert.False(applied);
    }

    [Fact]
    public async Task Logout_clears_pending_without_leaving_state_on_entity_removal()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        InvokeRelocate(kit.World, player, player.X + 120, player.Y, player.Z);
        Assert.True(player.ClientTeleportPending);

        Assert.True(TryDetach(kit.World, session));
        Assert.False(player.ClientTeleportPending);
        Assert.Equal(0, player.SpawnProtectedUntilMs);
    }

    [Fact]
    public async Task LeaveAsync_completes_while_client_teleport_pending()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        InvokeRelocate(kit.World, player, player.X + 120, player.Y, player.Z);
        Assert.True(player.ClientTeleportPending);

        await kit.World.LeaveAsync(session, CancellationToken.None);
        Assert.False(session.InWorld);
    }

    [Fact]
    public async Task Spawn_protection_blocks_damage_after_appearing_when_configured()
    {
        var (kit, _, _, player) = await EnterWithBridgeAsync(spawnProtectionSeconds: 30);
        InvokeRelocate(kit.World, player, player.X + 90, player.Y, player.Z);
        kit.World.CompletePlayerTeleportIfPending(player, "appearing");
        Assert.True(kit.World.IsPlayerSpawnShielded(player));
        int hp = player.CurHp;
        kit.World.ApplyTargetDamage(player, null, 500);
        Assert.Equal(hp, player.CurHp);
    }

    [Fact]
    public async Task Trade_refused_while_pending()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        var (_, partner) = await kit.EnterAsync(classId: 7, level: 40);
        InvokeRelocate(kit.World, player, player.X + 70, player.Y, player.Z);

        var tradeReq = new TradeRequestMsg { TargetObjectId = partner.ObjectId };
        Assert.Equal(ActionProtocol.TeleportPending,
            await kit.World.TryTradeRequestAsync(session, tradeReq, CancellationToken.None));
    }

    [Fact]
    public async Task Summon_left_behind_until_appearing_and_can_be_damaged()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        var summon = kit.World.SpawnServitor(player, SummonKat, 1)!;
        int summonHp = summon.CurHp;
        InvokeRelocate(kit.World, player, player.X + 600, player.Y, player.Z);
        Assert.True(player.ClientTeleportPending);

        kit.World.ApplyTargetDamage(summon, player, Math.Max(1, summonHp / 4));
        Assert.True(summon.CurHp < summonHp);
        Assert.True(player.ClientTeleportPending);

        kit.World.CompletePlayerTeleportIfPending(player, "appearing");
        Assert.Equal(player.X, summon.X);
        _ = session;
    }

    [Fact]
    public async Task Unsummon_while_owner_pending_does_not_break_completion()
    {
        var (kit, _, _, player) = await EnterWithBridgeAsync();
        var summon = kit.World.SpawnServitor(player, SummonKat, 1)!;
        int summonId = summon.ObjectId;
        InvokeRelocate(kit.World, player, player.X + 300, player.Y, player.Z);
        var unsummon = typeof(ZoneWorld).GetMethod("UnsummonOnLeave", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(unsummon);
        unsummon.Invoke(kit.World, [player]);
        Assert.False(kit.World.TryGetEntityById(summonId, out _));
        kit.World.CompletePlayerTeleportIfPending(player, "appearing");
        Assert.False(player.ClientTeleportPending);
    }

    [Fact]
    public async Task Double_net_relocate_keeps_pending_and_resets_timeout()
    {
        var (kit, _, _, player) = await EnterWithBridgeAsync();
        InvokeRelocate(kit.World, player, player.X + 40, player.Y, player.Z);
        long firstDeadline = player.ClientTeleportPendingUntilMs;
        InvokeRelocate(kit.World, player, player.X + 80, player.Y, player.Z);
        Assert.True(player.ClientTeleportPending);
        Assert.True(player.ClientTeleportPendingUntilMs >= firstDeadline);
    }

    [Fact]
    public async Task Relocate_without_net_teleport_does_not_set_pending_or_stop_toggles()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        player.KnownSkills[SilentMove] = 1;
        Assert.Null(await kit.World.TrySkillUseAsync(session, SilentMove, 0, CancellationToken.None));

        InvokeRelocate(kit.World, player, player.X + 5, player.Y + 5, player.Z, netTeleport: false);
        Assert.False(player.ClientTeleportPending);
        Assert.Contains(player.Abnormals, a => a.Id == SilentMove);
    }

    [Fact]
    public async Task Gm_keeps_toggle_skills_on_completed_teleport()
    {
        var gmPolicy = ZoneTestAdminPolicy.FromGrants([], new Dictionary<string, string> { ["KuK"] = "gm" });
        var store = MemoryAccountStore.InMemory();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, store: store, adminPolicy: gmPolicy);
        var (bridge, _) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("KuK", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok,
            store.TryAddCharacter("KuK", "GmOne", classId: 7, race: 1, sex: 0, out var gmChar, level: 40,
                maxHp: 100, hp: 100, maxMp: 80, mp: 80));
        var (session, player) = await kit.EnterAsync(new NetTestKit.Character(gmChar!.Account, gmChar.Id, gmChar.Name, gmChar.ClassId));
        player.KnownSkills[SilentMove] = 1;
        Assert.Null(await kit.World.TrySkillUseAsync(session, SilentMove, 0, CancellationToken.None));

        InvokeRelocate(kit.World, player, player.X + 200, player.Y, player.Z);
        kit.World.CompletePlayerTeleportIfPending(player, "appearing");
        Assert.Contains(player.Abnormals, a => a.Id == SilentMove);
    }

    [Fact]
    public async Task Summon_attack_order_refused_while_owner_pending()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        _ = kit.World.SpawnServitor(player, SummonKat, 1);
        InvokeRelocate(kit.World, player, player.X + 90, player.Y, player.Z);
        var cmd = new SummonCommandNetMsg { Kind = SummonCommandKind.Attack, TargetObjectId = session.ObjectId };
        Assert.Equal(ActionProtocol.TeleportPending,
            await kit.World.TrySummonCommandAsync(session, cmd, CancellationToken.None));
    }

    [Fact]
    public async Task Server_force_apply_debuff_still_blocked_while_spawn_shielded()
    {
        const int ForceApplyMute = 4215;
        var (kit, _, _, player) = await EnterWithBridgeAsync(spawnProtectionSeconds: 30);
        InvokeRelocate(kit.World, player, player.X + 60, player.Y, player.Z);
        kit.World.CompletePlayerTeleportIfPending(player, "appearing");
        Assert.True(kit.World.IsPlayerSpawnShielded(player));

        var template = kit.Game.Skills.Find(ForceApplyMute);
        Assert.NotNull(template);
        Assert.True(template.IsDebuff);
        Assert.True(template.TryLevelData(1, out var levelData));
        long now = kit.Now.ToUnixTimeMilliseconds();
        Assert.False(kit.World.TestApplyAbnormalFromSkill(template, levelData, player, now, player, force: false));
    }

    [Fact]
    public async Task Use_item_refused_while_client_teleport_pending()
    {
        var (kit, _, session, player) = await EnterWithBridgeAsync();
        Assert.Null(await kit.World.TryGiveItemAsync(session, Stem, 1, CancellationToken.None));
        int objectId = player.Inventory!.Items.Single(i => i.ItemId == Stem).ObjectId;
        InvokeRelocate(kit.World, player, player.X + 55, player.Y, player.Z);
        Assert.Equal(ActionProtocol.TeleportPending,
            await kit.World.TryUseItemAsync(session, objectId, CancellationToken.None));
    }
}
using System.Linq;
using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Auto-shot recharge after a discharge must not call the economy ledger inside <c>pending-hits</c> or
/// <c>melee-hits</c>. The hit that spent the charge finishes (damage, <c>MagicSkillLaunched</c>, death); recharge
/// runs at the stage barrier.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PendingHitsAutoShotRechargeTests
{
    const int MobId = 9_301_501;
    const int MobId2 = 9_301_502;
    const int SonicBlaster = 6;
    const int SonicFocus = 8;
    const int DeathSpike = 1148;
    const int CursedBone = 2508;
    const int CGgradeSoulshot = 1464;
    const int NoGradeSpiritshot = 2509;

    static SpawnCatalog Map(int mobHp = 50_000) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["auto-shot-barrier"] = new("auto-shot-barrier", true,
            [
                new SpawnNpcDefinition(MobId, 90_301, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, mobHp, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true),
                new SpawnNpcDefinition(MobId2, 90_302, "Gremlin", NetTestKit.ElfX + 35, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> GladiatorAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(), "auto-shot-barrier");
        var (session, player) = await kit.EnterAsync(classId: 2, race: 0, level: 80);
        foreach (var row in kit.Game.SkillTrees.FindClass(2)!.Skills.Where(e => e.GetLevel <= player.Level))
            player.KnownSkills[row.SkillId] = row.Level;
        player.KnownSkills[SonicBlaster] = 37;
        player.KnownSkills[SonicFocus] = 7;
        player.CurMp = player.MaxMp = 5000;
        player.ForceCharges = 2;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(2523));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Soulshots;
        bag.Add(CGgradeSoulshot, per * 20);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, CGgradeSoulshot, true, CancellationToken.None));
        Assert.True(player.SoulshotCharged);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        return (kit, session, player, rec);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> MageAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(), "auto-shot-barrier");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(CursedBone, 10);
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        if (bag.GetEquipped(PaperdollSlot.RHand)?.Template.Spiritshots is not > 0)
            bag.Equip(bag.Add(99)); // Apprentice's Spellbook — no-grade, 1 spiritshot per charge
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(NoGradeSpiritshot, per * 20);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, NoGradeSpiritshot, true, CancellationToken.None));
        Assert.True(player.SpiritshotCharge > 0);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        return (kit, session, player, rec);
    }

    [Fact]
    public async Task Physical_skill_auto_soulshot_hits_and_recharges_on_pending_hits_barrier()
    {
        var (kit, session, player, rec) = await GladiatorAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int hpBefore = mob.CurHp;
        int shotsBefore = player.Inventory!.FindByItemId(CGgradeSoulshot)!.Count;

        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicBlaster, MobId, CancellationToken.None));
        Assert.True(player.SoulshotCharged, "Mobius spends the soulshot at hit time, not at cast start");

        kit.Now = kit.Now.AddMilliseconds(2500);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(mob.CurHp < hpBefore, "pending-hits must apply skill damage");
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillLaunched)));
        Assert.True(player.SoulshotCharged, "barrier recharge after the hit");
        Assert.True(player.Inventory.FindByItemId(CGgradeSoulshot)!.Count < shotsBefore,
            "another stack charge was consumed for the recharge");
        Assert.Null(player.PendingHit);
    }

    [Fact]
    public async Task Magic_skill_auto_spiritshot_hits_and_recharges_on_pending_hits_barrier()
    {
        var (kit, session, player, rec) = await MageAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int hpBefore = mob.CurHp;
        int spsBefore = player.Inventory!.FindByItemId(NoGradeSpiritshot)!.Count;

        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));
        Assert.True(player.SpiritshotCharge > 0, "Mobius spends the spiritshot at hit time, not at cast start");

        kit.Now = kit.Now.AddMilliseconds(5000);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(mob.CurHp < hpBefore);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillLaunched)));
        Assert.Null(player.PendingHit);
        Assert.True(player.SpiritshotCharge > 0, "barrier recharge after the hit");
        Assert.True(player.Inventory.FindByItemId(NoGradeSpiritshot)!.Count < spsBefore,
            "another stack charge was consumed for the recharge");
    }

    sealed class AlwaysHit(int value) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(value, 0, Math.Max(0, maxValue - 1));
        public override int Next(int minValue, int maxValue) => Math.Clamp(value, minValue, maxValue - 1);
    }

    [Fact]
    public async Task Melee_auto_soulshot_recharges_through_melee_hits_stage()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(), "auto-shot-barrier",
            combatRandom: new AlwaysHit(0));
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        var bag = player.Inventory!;
        if (bag.GetEquipped(PaperdollSlot.RHand)?.Template.Soulshots is not > 0)
            bag.Equip(bag.Add(219));
        bag.Add(1835, 100);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, 1835, true, CancellationToken.None));
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int hpBefore = mob.CurHp;

        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        Assert.False(player.SoulshotCharged);
        player.Intent.AutoAttackTargetId = 0;

        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(mob.CurHp < hpBefore);
        Assert.True(player.SoulshotCharged);
        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)));
    }

    [Fact]
    public async Task Physical_skill_with_auto_soulshot_can_kill_and_cast_again_after_reuse()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(mobHp: 50), "auto-shot-barrier");
        var (session, player) = await kit.EnterAsync(classId: 2, race: 0, level: 80);
        foreach (var row in kit.Game.SkillTrees.FindClass(2)!.Skills.Where(e => e.GetLevel <= player.Level))
            player.KnownSkills[row.SkillId] = row.Level;
        player.KnownSkills[SonicBlaster] = 37;
        player.ForceCharges = 2;
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(2523));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Soulshots;
        bag.Add(CGgradeSoulshot, per * 20);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, CGgradeSoulshot, true, CancellationToken.None));
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.True(kit.World.TryGetEntityById(MobId, out _));

        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicBlaster, MobId, CancellationToken.None));
        kit.Now = kit.Now.AddMilliseconds(2500);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.NotEmpty(rec.Of(nameof(IWorldEventPublisher.FanoutDie)));
        Assert.True(player.SoulshotCharged);

        kit.Now = kit.Now.AddSeconds(12);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        player.ForceCharges = 2;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId2, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicBlaster, MobId2, CancellationToken.None));
        Assert.NotNull(player.PendingHit);
        Assert.True(player.SoulshotCharged, "first hit recharged before the second cast fires its charge");
    }
}
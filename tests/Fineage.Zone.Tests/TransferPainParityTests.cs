using Fineage.Accounts;
using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis Interlude C6 / L2Off PTS parity for Transfer Pain (skill 1262, <c>transDam</c>).
/// </summary>
public sealed class TransferPainPlanParityTests
{
    [Fact]
    public void Cp_absorbs_owner_damage_after_transfer_pain_is_computed()
    {
        // 100 incoming, 50% transfer → 50 on owner before CP; CP 200 absorbs all of it.
        var plan = IncomingDamage.PlanPlayer(100, transDamPercent: 50, servitorHp: 500, 0, 0, 0, 0, 0);
        var split = TargetDamage.Split(plan.Remaining, currentCp: 200, currentHp: 1_000, cpAbsorbs: true);
        Assert.Equal(50, plan.ToServitor);
        Assert.Equal(new DamageSplit(50, 0), split);
    }
}

public sealed class TransferPainWorldParityTests
{
    const int SummonKat = 1111;
    static void ApplyBuff(ZoneEntity target, int skillId, int skillLevel, int abnormalLevel = 1)
    {
        Assert.True(ZoneAbnormals.Apply(target.Abnormals, skillId, abnormalLevel, durationSeconds: 600, nowUnixMs: 0, skillLevel: skillLevel));
    }

    static async Task<(NetTestKit Kit, ZoneEntity Attacker, ZoneEntity Target)> SetupAsync(int targetClassId = 25)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, attacker) = await kit.EnterAsync(classId: 0, level: 40, x: NetTestKit.ElfX - 100);
        var (_, target) = await kit.EnterAsync(classId: targetClassId, level: 40);
        target.MaxHp = target.CurHp = 1_000;
        target.MaxCp = target.CurCp = 200;
        return (kit, attacker, target);
    }

    static ZoneEntity SpawnServitorAt(NetTestKit kit, ZoneEntity owner, int dx, int dy, int dz)
    {
        var servitor = kit.World.SpawnServitor(owner, SummonKat, 1);
        Assert.NotNull(servitor);
        servitor!.MaxHp = servitor.CurHp = 500;
        servitor.X = owner.X + dx;
        servitor.Y = owner.Y + dy;
        servitor.Z = owner.Z + dz;
        return servitor;
    }

    [Fact]
    public async Task At_899_units_3d_transfer_pain_diverts_damage()
    {
        var (kit, attacker, target) = await SetupAsync();
        var servitor = SpawnServitorAt(kit, target, 899, 0, 0);
        ApplyBuff(target, skillId: 1262, skillLevel: 5);

        var dealt = kit.World.ApplyTargetDamageOnStep(target, attacker, 100);
        Assert.Equal(450, servitor.CurHp);
        Assert.Equal(new DamageSplit(50, 0), dealt.Split);
    }

    [Fact]
    public async Task At_900_units_3d_transfer_pain_does_not_apply()
    {
        var (kit, attacker, target) = await SetupAsync();
        var servitor = SpawnServitorAt(kit, target, 900, 0, 0);
        ApplyBuff(target, skillId: 1262, skillLevel: 5);

        var dealt = kit.World.ApplyTargetDamageOnStep(target, attacker, 100);
        Assert.Equal(500, servitor.CurHp);
        Assert.Equal(new DamageSplit(100, 0), dealt.Split);
        Assert.Equal(0, dealt.TransferPainToServitor);
    }

    [Fact]
    public async Task Vertical_separation_can_push_3d_distance_to_900_without_transfer()
    {
        var (kit, attacker, target) = await SetupAsync();
        var servitor = SpawnServitorAt(kit, target, 0, 0, 900);
        ApplyBuff(target, skillId: 1262, skillLevel: 5);

        kit.World.ApplyTargetDamageOnStep(target, attacker, 100);
        Assert.Equal(500, servitor.CurHp);
    }

    [Fact]
    public async Task With_cp_transfer_is_computed_before_cp_absorbs_the_remainder()
    {
        var (kit, attacker, target) = await SetupAsync();
        var servitor = SpawnServitorAt(kit, target, 0, 0, 0);
        ApplyBuff(target, skillId: 1262, skillLevel: 5);
        target.MaxCp = target.CurCp = 200;

        var dealt = kit.World.ApplyTargetDamageOnStep(target, attacker, 100);
        Assert.Equal(450, servitor.CurHp);
        Assert.Equal(new DamageSplit(50, 0), dealt.Split);
        Assert.Equal(150, target.CurCp);
        Assert.Equal(1_000, target.CurHp);
    }

    [Fact]
    public async Task Servitor_hp_cap_returns_remainder_to_owner()
    {
        var (kit, attacker, target) = await SetupAsync();
        var servitor = SpawnServitorAt(kit, target, 0, 0, 0);
        servitor.MaxHp = servitor.CurHp = 20;
        ApplyBuff(target, skillId: 1262, skillLevel: 5);

        var dealt = kit.World.ApplyTargetDamageOnStep(target, attacker, 100);
        Assert.Equal(1, servitor.CurHp);
        Assert.Equal(new DamageSplit(81, 0), dealt.Split);
    }

    [Fact]
    public async Task Self_damage_does_not_transfer_to_servitor()
    {
        var (kit, _, target) = await SetupAsync();
        var servitor = SpawnServitorAt(kit, target, 0, 0, 0);
        ApplyBuff(target, skillId: 1262, skillLevel: 5);

        kit.World.ApplyTargetDamageOnStep(target, target, 100);
        Assert.Equal(500, servitor.CurHp);
    }

    [Fact]
    public async Task Skill_hp_cost_does_not_transfer_to_servitor()
    {
        var (kit, _, target) = await SetupAsync();
        var servitor = SpawnServitorAt(kit, target, 0, 0, 0);
        ApplyBuff(target, skillId: 1262, skillLevel: 5);
        int hpBefore = target.CurHp;

        Assert.True(kit.World.ConsumeSkillHp(target, 50));
        Assert.Equal(hpBefore - 50, target.CurHp);
        Assert.Equal(500, servitor.CurHp);
    }

    [Fact]
    public async Task Pet_does_not_receive_transfer_pain()
    {
        var (kit, attacker, target) = await SetupAsync();
        var pet = kit.World.SpawnServitor(target, SummonKat, 1)!;
        pet.MaxHp = pet.CurHp = 500;
        pet.Summon = new SummonState { OwnerObjectId = target.ObjectId, Kind = SummonKindNet.Pet, SkillId = SummonKat, SkillLevel = 1 };
        ApplyBuff(target, skillId: 1262, skillLevel: 5);

        var dealt = kit.World.ApplyTargetDamageOnStep(target, attacker, 100);
        Assert.Equal(500, pet.CurHp);
        Assert.Equal(new DamageSplit(100, 0), dealt.Split);
        Assert.Equal(0, dealt.TransferPainToServitor);
    }

    [Fact]
    public async Task Dot_with_playable_effector_transfers_like_acis()
    {
        var (kit, attacker, target) = await SetupAsync();
        var servitor = SpawnServitorAt(kit, target, 0, 0, 0);
        ApplyBuff(target, skillId: 1262, skillLevel: 5);
        target.MaxHp = 1_000;
        target.CurHp = 1_000;
        target.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = 96, // Bleed lv1: 25 HP per tick
            SkillLevel = 1,
            Slot = "BLEEDING",
            ExpiresAtUnixMs = kit.Now.ToUnixTimeMilliseconds() + 60_000,
            NextDotAtUnixMs = 0,
            EffectorObjectId = attacker.ObjectId
        });

        kit.World.AdvanceDotDamage(target, kit.Now.ToUnixTimeMilliseconds() + 1);
        // aCis PcStatus.reduceHp has no isDOT guard on the transfer-pain block; bleed 25 at 50% → 12 / 13.
        Assert.Equal(488, servitor.CurHp);
        Assert.Equal(187, target.CurCp);
        Assert.Equal(1_000, target.CurHp);
    }

    [Fact]
    public async Task Pvp_attacker_gets_dual_damage_system_message()
    {
        var (kit, _, attacker, _, target, _) = await NetPvpTests.SetupAsync();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        target.PvpFlagged = true;
        target.MaxHp = target.CurHp = 10_000;
        target.MaxCp = target.CurCp = 0;
        var servitor = SpawnServitorAt(kit, target, 0, 0, 0);
        ApplyBuff(target, skillId: 1262, skillLevel: 5);

        kit.World.ApplySkillDamageToPlayerOnStep(attacker, target, 100, kit.Now.ToUnixTimeMilliseconds());

        var line = rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Select(args => (SystemMessageMsg)args[1]!)
            .Single(m => m.Id == CombatProtocol.GivenTargetAndServitorDamage);
        Assert.Equal(["50", "50"], line.Params);
        Assert.Equal(450, servitor.CurHp);
    }
}
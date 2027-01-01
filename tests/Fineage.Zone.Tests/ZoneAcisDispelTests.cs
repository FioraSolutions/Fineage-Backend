using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.Tests.Support;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 dispel / cancel / cleanse (FIN-1046 PR2).</summary>
public sealed class ZoneAcisDispelTests
{
    const int Cancellation = 1056;
    const int Cleanse = 1409;
    const int WindWalk = 1204;
    const int Shield = 1040;
    const int Slow = 1160;
    const int WarriorBane = 1350;
    const int PaBuffLow = 1003;
    const int PaBuffHigh = 1068;

    static SkillDefinition RequireSkill(NetTestKit kit, int id) =>
        kit.Game.Skills.Find(id) ?? throw new InvalidOperationException($"skill {id} missing");

    [Fact]
    public void Cancellation_catalog_carries_acis_cancel_power_and_cap()
    {
        var skill = RequireSkill(new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled), Cancellation);
        Assert.Equal("CANCEL", skill.AcisSkillType);
        Assert.Equal(80, skill.EffectPowerAt(1));
        Assert.Equal(5, skill.MaxNegatedEffects);
    }

    [Fact]
    public void Acis_cancel_buffs_respects_max_and_skips_toggle_debuff()
    {
        var lookup = ZoneAbnormals.CreateDispelLookup(id => RequireSkill(
            new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled), id));
        var list = new List<ZoneAbnormalEntry>();
        long now = 0;
        void Add(int id, bool debuff = false, bool inUse = true)
        {
            var s = RequireSkill(new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled), id);
            Assert.True(s.TryLevelData(1, out var ld));
            list.Add(new ZoneAbnormalEntry
            {
                Id = id,
                SkillLevel = 1,
                StackInUse = inUse,
                StackType = "pa_up",
                StackOrder = 1,
                ExpiresAtUnixMs = now + s.AbnormalTimeSeconds * 1000L,
                Slot = s.AbnormalType
            });
        }

        Add(WindWalk);
        Add(Shield);
        Add(Slow, debuff: true);
        var always = new AlwaysLandCombatRandom();
        int removed = ZoneAbnormals.AcisCancelBuffs(
            list, 5, cancelMagicLevel: 74, skillPower: 80, cancelVulnMultiplier: 1,
            minRate: 25, maxRate: 75, now, always, lookup);
        Assert.Equal(2, removed);
        Assert.Single(list);
        Assert.Equal(Slow, list[0].Id);
    }

    [Fact]
    public void Dispel_by_slot_acis_promotes_suspended_stack()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var lookup = ZoneAbnormals.CreateDispelLookup(kit.Game.Skills.Find);
        var list = new List<ZoneAbnormalEntry>();
        long now = 0;
        Assert.True(ZoneAbnormals.Apply(list, new ZoneAbnormalApplyArgs
        {
            EffectId = PaBuffHigh,
            AbnormalLevel = 3,
            DurationSeconds = 120,
            NowUnixMs = now,
            SkillLevel = 3,
            StackType = "pa_up",
            StackOrder = 3,
            MaxBuffCount = 24,
            SkillResolver = new EffectListSlotPolicy.SkillResolver(_ => false, _ => false, _ => "BUFF"),
            AcisSkillType = "BUFF",
            MobiusSlot = "PA_UP"
        }));
        Assert.True(ZoneAbnormals.Apply(list, new ZoneAbnormalApplyArgs
        {
            EffectId = PaBuffLow,
            AbnormalLevel = 1,
            DurationSeconds = 120,
            NowUnixMs = now,
            SkillLevel = 1,
            StackType = "pa_up",
            StackOrder = 1,
            MaxBuffCount = 24,
            SkillResolver = new EffectListSlotPolicy.SkillResolver(_ => false, _ => false, _ => "BUFF"),
            AcisSkillType = "BUFF",
            MobiusSlot = "PA_UP"
        }));
        var active = Assert.Single(list, e => e.StackInUse);
        Assert.Equal(PaBuffHigh, active.Id);

        int removed = ZoneAbnormals.DispelBySlotAcis(
            list, "PA_UP", 1, cancelMagicLevel: 76, skillPower: 80, cancelVulnMultiplier: 1,
            minRate: 40, maxRate: 95, now, new AlwaysLandCombatRandom(), lookup);
        Assert.Equal(1, removed);
        Assert.Single(list);
        Assert.True(list[0].StackInUse);
        Assert.Equal(PaBuffLow, list[0].Id);
    }

    [Fact]
    public async Task Cleanse_removes_debuffs_and_keeps_buffs()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var (session, player) = await kit.EnterAsync(classId: 10, level: 80);
        player.KnownSkills[Cleanse] = 1;
        player.CurMp = 500;
        Assert.Null(await kit.World.TryGiveItemAsync(session, 8874, 2, default));

        void Force(int id)
        {
            var t = RequireSkill(kit, id);
            Assert.True(t.TryLevelData(1, out var d));
            Assert.True(kit.World.ApplyAbnormalFromSkill(t, d, player, force: true));
        }

        Force(WindWalk);
        Force(Slow);
        Assert.Contains(player.Abnormals, a => a.Id == Slow);
        Assert.Null(await kit.World.TrySkillUseAsync(session, Cleanse, player.ObjectId, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(session);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == Slow);
        Assert.Contains(player.Abnormals, a => a.Id == WindWalk);
    }

    [Fact]
    public async Task Warrior_bane_strips_matching_slot_on_hit()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting",
            combatRandom: new AlwaysLandCombatRandom());
        var mob = kit.World.FirstAttackableNpc()!;
        var (session, player) = await kit.EnterAsync(classId: 10, level: 80, x: mob.X, y: mob.Y, z: mob.Z);
        player.KnownSkills[WarriorBane] = 1;
        player.CurMp = 500;
        var ww = RequireSkill(kit, WindWalk);
        Assert.True(ww.TryLevelData(1, out var wwLv));
        Assert.True(kit.World.ApplyAbnormalFromSkill(ww, wwLv, mob, force: true));
        Assert.Contains(mob.Abnormals, a => a.Id == WindWalk);
        Assert.Null(await kit.World.TrySkillUseAsync(session, WarriorBane, mob.ObjectId, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(session);
        Assert.DoesNotContain(mob.Abnormals, a => a.Id == WindWalk);
    }

}
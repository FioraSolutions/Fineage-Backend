using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Interlude C6 <c>BlockBuffSlot</c> parity (FIN-1038 PR B).</summary>
[Trait("Category", "Integration")]
public sealed class BlockBuffSlotIntegrationTests
{
    const int DefenseAura = 91;
    const int Shield = 1040;
    const int WindWalk = 1204;
    const int BlockShield = 1358;
    const int BlockWindWalk = 1359;
    const int SongOfEarth = 264;
    const int EarthChant = 1391;

    static readonly EffectListSlotPolicy.SkillResolver BuffCapResolver = new(_ => false, _ => false, _ => "BUFF");

    static SkillDefinition Skill(NetTestKit kit, int id) =>
        kit.Game.Skills.Find(id) ?? throw new InvalidOperationException($"skill {id}");

    [Fact]
    public async Task Block_shield_rejects_pd_up_buffs_until_expiry()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        var aura = Skill(kit, DefenseAura);
        var shield = Skill(kit, Shield);
        var block = Skill(kit, BlockShield);
        Assert.True(aura.TryLevelData(1, out var auraLv));
        Assert.True(shield.TryLevelData(1, out var shieldLv));
        Assert.True(block.TryLevelData(1, out var blockLv));

        Assert.True(kit.World.ApplyAbnormalFromSkill(shield, shieldLv, player, force: true));

        Assert.True(kit.World.ApplyAbnormalFromSkill(block, blockLv, player, force: true));
        Assert.Contains(player.Abnormals, a => a.Id == BlockShield);
        int buffSlotsAfterBlock = EffectListSlotPolicy.CountBuffSlots(
            player.Abnormals, kit.World.TestAbnormalSkillResolver);

        Assert.True(kit.World.ApplyAbnormalFromSkill(shield, shieldLv, player, force: true));
        Assert.True(kit.World.ApplyAbnormalFromSkill(aura, auraLv, player, force: true));
        Assert.DoesNotContain(player.Abnormals, a => a.Id == Shield);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == DefenseAura);
        Assert.Equal(buffSlotsAfterBlock, EffectListSlotPolicy.CountBuffSlots(
            player.Abnormals, kit.World.TestAbnormalSkillResolver));

        long expiry = player.Abnormals.Single(a => a.Id == BlockShield).ExpiresAtUnixMs;
        kit.AdvanceToTickCovering(expiry + 1);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == BlockShield);

        Assert.True(kit.World.ApplyAbnormalFromSkill(shield, shieldLv, player, force: true));
        Assert.Contains(player.Abnormals, a => a.Id == Shield);
    }

    [Fact]
    public async Task Block_shield_allows_song_of_earth_but_blocks_earth_chant_pa_pd_up()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        var song = Skill(kit, SongOfEarth);
        var chant = Skill(kit, EarthChant);
        var block = Skill(kit, BlockShield);
        Assert.True(song.TryLevelData(1, out var songLv));
        Assert.True(chant.TryLevelData(1, out var chantLv));
        Assert.True(block.TryLevelData(1, out var blockLv));

        Assert.True(kit.World.ApplyAbnormalFromSkill(block, blockLv, player, force: true));

        Assert.True(kit.World.ApplyAbnormalFromSkill(song, songLv, player, force: true));
        Assert.Contains(player.Abnormals, a => a.Id == SongOfEarth);

        Assert.True(kit.World.ApplyAbnormalFromSkill(chant, chantLv, player, force: true));
        Assert.DoesNotContain(player.Abnormals, a => a.Id == EarthChant);
    }

    [Fact]
    public async Task Block_wind_walk_rejects_speed_up_buffs_until_dispelled()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        var walk = Skill(kit, WindWalk);
        var block = Skill(kit, BlockWindWalk);
        Assert.True(walk.TryLevelData(1, out var walkLv));
        Assert.True(block.TryLevelData(1, out var blockLv));

        Assert.True(kit.World.ApplyAbnormalFromSkill(walk, walkLv, player, force: true));
        Assert.Contains(player.Abnormals, a => a.Id == WindWalk);

        Assert.True(kit.World.ApplyAbnormalFromSkill(block, blockLv, player, force: true));
        Assert.True(kit.World.ApplyAbnormalFromSkill(walk, walkLv, player, force: true));
        Assert.DoesNotContain(player.Abnormals, a => a.Id == WindWalk);

        Assert.True(ZoneAbnormals.RemoveBySkillId(player.Abnormals, BlockWindWalk));
        Assert.True(kit.World.ApplyAbnormalFromSkill(walk, walkLv, player, force: true));
        Assert.Contains(player.Abnormals, a => a.Id == WindWalk);
    }

    [Fact]
    public async Task Blocked_buff_does_not_evict_oldest_when_bar_is_full()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        player.KnownSkills[EffectListSlotPolicy.DivineInspirationSkillId] = 0;
        var block = Skill(kit, BlockShield);
        var shield = Skill(kit, Shield);
        Assert.True(block.TryLevelData(1, out var blockLv));
        Assert.True(shield.TryLevelData(1, out var shieldLv));

        long now = 0;
        for (int i = 0; i < EffectListSlotPolicy.MaxBuffsBase; i++)
        {
            var args = new ZoneAbnormalApplyArgs
            {
                EffectId = 50_000 + i,
                AbnormalLevel = 1,
                DurationSeconds = 120,
                NowUnixMs = now,
                SkillLevel = 1,
                StackType = $"cap_{i}",
                MaxBuffCount = EffectListSlotPolicy.MaxBuffsBase,
                SkillResolver = BuffCapResolver,
                AcisSkillType = "BUFF"
            };
            Assert.True(ZoneAbnormals.Apply(player.Abnormals, args));
        }

        int oldestId = 50_000;
        Assert.Contains(player.Abnormals, a => a.Id == oldestId);
        Assert.Equal(EffectListSlotPolicy.MaxBuffsBase, EffectListSlotPolicy.CountBuffSlots(player.Abnormals, BuffCapResolver));

        Assert.True(kit.World.ApplyAbnormalFromSkill(block, blockLv, player, force: true));
        int capSlotsAfterBlock = EffectListSlotPolicy.CountBuffSlots(player.Abnormals, BuffCapResolver);
        Assert.True(kit.World.ApplyAbnormalFromSkill(shield, shieldLv, player, force: true));
        Assert.Contains(player.Abnormals, a => a.Id == oldestId);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == Shield);
        Assert.Equal(EffectListSlotPolicy.MaxBuffsBase, player.Abnormals.Count(a => a.Id >= 50_000));
        Assert.Equal(capSlotsAfterBlock, EffectListSlotPolicy.CountBuffSlots(player.Abnormals, BuffCapResolver));
    }

    [Fact]
    public async Task Block_shield_blocks_incoming_shield_by_abnormal_type_and_pd_up_stack()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync();
        var shield = Skill(kit, Shield);
        var block = Skill(kit, BlockShield);
        Assert.True(shield.TryLevelData(1, out var shieldLv));
        Assert.True(block.TryLevelData(1, out var blockLv));
        Assert.True(kit.World.ApplyAbnormalFromSkill(block, blockLv, player, force: true));

        Assert.True(BlockBuffSlotPolicy.IsBuffBlocked(
            player.Abnormals,
            shield.SkillId,
            shieldLv.Level,
            shield.AbnormalType,
            shield.IsDebuff,
            SkillEffectCatalog.LoadDefault(),
            AcisSkillEffectStackCatalog.LoadDefault(),
            kit.World.TestAbnormalSkillResolver));

        int count = player.Abnormals.Count;
        Assert.True(kit.World.ApplyAbnormalFromSkill(shield, shieldLv, player, force: true));
        Assert.Equal(count, player.Abnormals.Count);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == Shield && !a.StackInUse);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == Shield);
    }
}
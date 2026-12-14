using Fineage.Protocol;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// A cast whose skill carries an <c>itemConsumeId</c> must survive the hit-time stage: the consumable is spent at cast
/// start (Mobius <c>beginCast</c>), never inside the region body that resolves the pending hit, where the economy
/// ledger refuses a move. Before the fix that exception took the whole <c>pending-hits</c> stage down and the hit — or
/// the servitor spawn — never applied.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SkillConsumableAtCastStartTests
{
    const int DeathSpike = 1148;
    const int SummonKatTheCat = 1111;
    const int CursedBone = 2508;
    const int CrystalD = 1458;
    const int MobId = 9_200_888;

    static SpawnCatalog Map(int mobX, int mobY) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["consumables"] = new("consumables", true,
            [
                new SpawnNpcDefinition(MobId, 90000 + 1, "Gremlin", mobX, mobY, NetTestKit.ElfZ, 0, true, 500_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    [Theory]
    [InlineData(300)]
    [InlineData(850)]
    public async Task Death_spike_spends_the_bone_at_cast_start_and_still_hits(int distance)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX + distance, NetTestKit.ElfY), "consumables");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(CursedBone, 10);
        player.CurMp = player.MaxMp = 5000;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int hpBefore = mob.CurHp;

        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));

        // Mobius beginCast: the bone is gone the moment the cast starts, long before the hit lands.
        Assert.Equal(9, player.Inventory.CountOf(CursedBone));
        Assert.Equal(hpBefore, mob.CurHp);

        kit.Now = kit.Now.AddMilliseconds(5000);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(mob.CurHp < hpBefore, $"Death Spike dealt no damage at {distance} (hp {mob.CurHp}/{hpBefore})");
        Assert.Equal(9, player.Inventory.CountOf(CursedBone));
    }

    [Fact]
    public async Task Summon_skill_spawns_the_servitor_at_hit_time_on_the_tick_stage()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX + 400, NetTestKit.ElfY), "consumables");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 40);
        player.KnownSkills[SummonKatTheCat] = 1;
        player.Inventory!.Add(CrystalD, 10);
        player.CurMp = player.MaxMp = 5000;

        Assert.Null(await kit.World.TrySkillUseAsync(session, SummonKatTheCat, targetObjectId: 0, CancellationToken.None));
        Assert.Equal(7, player.Inventory.CountOf(CrystalD));
        Assert.Null(kit.World.SummonOfForTest(player));

        // hitTime 15000 for Kat the Cat; land it on the real pending-hits stage, not the test hook.
        kit.Now = kit.Now.AddMilliseconds(16_000);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        ZoneEntity? summon = kit.World.SummonOfForTest(player);
        Assert.NotNull(summon);
        Assert.Equal(player.ObjectId, summon!.Summon!.OwnerObjectId);
        Assert.Equal(7, player.Inventory.CountOf(CrystalD));
    }

    [Fact]
    public async Task Cast_is_refused_when_the_consumable_is_missing()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(NetTestKit.ElfX + 300, NetTestKit.ElfY), "consumables");
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.CurMp = player.MaxMp = 5000;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        // Mobius Skill.checkCondition at cast start: INCORRECT_ITEM_COUNT_2 + abortCast, no cast and no MP paid. The
        // message is the refusal; the bag is never touched, so the hit-time path cannot fail on a short count.
        int mpBefore = player.CurMp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));
        Assert.Equal(mpBefore, player.CurMp);
        Assert.Equal(0, player.CastingUntilMs);
        Assert.Null(player.PendingHit);
    }
}

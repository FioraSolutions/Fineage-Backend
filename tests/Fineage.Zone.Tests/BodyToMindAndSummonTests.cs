using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Body To Mind (1157, Mobius <c>hpConsume</c> + <c>ManaHeal</c>) and the servitor summon family: the skill must move
/// both bars, and a summons must actually materialize an entity with its own stat window.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BodyToMindAndSummonTests
{
    const int BodyToMind = 1157;
    const int SummonKatTheCat = 1111;
    const int SummonFelineQueen = 1331;
    const int CrystalD = 1458;
    const int CrystalC = 1459;

    static NetTestKit Kit() => KitWithRecorder().Kit;

    static (NetTestKit Kit, NetBridgeRecorder Recorder) KitWithRecorder()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["summons"] = new("summons", true, [])
            }),
            "summons",
            geo: GeoEngine.Empty
);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, rec);
    }

    [Fact]
    public async Task Body_to_mind_spends_hp_and_restores_mp_at_hit_time()
    {
        var (kit, recorder) = KitWithRecorder();
        var (session, player) = await kit.EnterAsync(classId: 25, race: 0, level: 70);
        player.KnownSkills[BodyToMind] = 1;
        player.CurMp = 100;
        player.CurHp = player.MaxHp;
        int hpBefore = player.CurHp;
        recorder.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, BodyToMind, targetObjectId: 0, CancellationToken.None));

        // Mobius onMagicHitTimer pays hpConsume at hit time, not at cast start: nothing is taken while the cast runs, so
        // an Escape/edit abort costs no HP. MP is the only thing already paid here.
        Assert.Equal(hpBefore, player.CurHp);
        Assert.DoesNotContain(recorder.Of("FanoutStatusUpdate"), args =>
            args[1] is StatusUpdateMsg s && s.HpIsSkillCost);

        kit.World.ResolvePendingHitForTest(player);

        Assert.True(player.CurMp > 100, $"Body To Mind must restore MP, got {player.CurMp}");
        Assert.Equal(hpBefore - 131, player.CurHp);
        // The HP drop travels flagged as a skill cost: the client plays no hurt voice/flinch for it.
        Assert.Contains(recorder.Of("FanoutStatusUpdate"), args =>
            args[1] is StatusUpdateMsg s && s.HpIsSkillCost &&
            s.AttributeIds.Contains(InterludeStatus.CurHp) && s.Values.Contains(player.CurHp));
    }

    [Fact]
    public async Task Body_to_mind_refuses_when_the_hp_cost_would_kill_the_caster()
    {
        NetTestKit kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 25, race: 0, level: 70);
        player.KnownSkills[BodyToMind] = 1;
        player.CurHp = 10;
        int mpBefore = player.CurMp;

        // Mobius Skill.checkCondition → NOT_ENOUGH_HP (23): the cast never starts, nothing is paid, no MP restored.
        Assert.Equal(SkillProtocol.Hp,
            await kit.World.TrySkillUseAsync(session, BodyToMind, targetObjectId: 0, CancellationToken.None));

        Assert.Equal(10, player.CurHp);
        Assert.Equal(mpBefore, player.CurMp);
    }

    [Fact]
    public async Task Summon_spawns_a_servitor_entity_owned_by_the_caster()
    {
        NetTestKit kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 25, race: 0, level: 40);
        player.KnownSkills[SummonKatTheCat] = 1;
        player.Inventory!.Add(CrystalD, 10);

        Assert.Null(await kit.World.TrySkillUseAsync(session, SummonKatTheCat, targetObjectId: 0, CancellationToken.None));
        kit.World.ResolvePendingHitForTest(player);

        ZoneEntity? summon = kit.World.SummonOfForTest(player);
        Assert.NotNull(summon);
        Assert.Equal(player.ObjectId, summon!.Summon!.OwnerObjectId);
        Assert.True(summon.MaxHp > 0);
        Assert.Equal(7, player.Inventory.CountOf(CrystalD));
    }

    [Fact]
    public async Task Summon_reaches_the_client_as_a_known_entity_and_a_summon_info()
    {
        var (kit, recorder) = KitWithRecorder();
        var (session, player) = await kit.EnterAsync(classId: 25, race: 0, level: 40);
        player.KnownSkills[SummonKatTheCat] = 1;
        player.Inventory!.Add(CrystalD, 10);
        recorder.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, SummonKatTheCat, targetObjectId: 0, CancellationToken.None));
        kit.World.ResolvePendingHitForTest(player);

        ZoneEntity summon = Assert.IsType<ZoneEntity>(kit.World.SummonOfForTest(player));

        // The client only draws what its knownlist says exists: the spawn has to push the EntitySpawn diff, not just
        // register the object server-side.
        var knownlist = recorder.Of("FanoutKnownlistDiff");
        Assert.Contains(knownlist, args =>
            args[1] is IReadOnlyCollection<int> added && added.Contains(summon.ObjectId));
        Assert.NotEmpty(recorder.Of("FanoutSummonInfo"));
    }

    [Fact]
    public void Summon_catalog_covers_every_summon_skill_in_the_datapack()
    {
        var catalog = Fineage.Game.Services.SummonCatalog.LoadDefault();
        var skills = TestCatalogs.Game.Skills;

        // Mobius has no way to cast a Summon effect that the catalog does not know: a missing row is a data gap, the
        // skill would silently do nothing. Cubic / Summon Friend / Treasure Key rows are not servitor summons.
        foreach (int skillId in new[] { 1111, 1128, 1225, 1226, 1227, 1228, 1276, 1277, 1278, 1331, 1332, 1333, 1406, 1407, 1408 })
        {
            Assert.True(catalog.IsSummonSkill(skillId), $"summon skill {skillId} ({skills.Find(skillId)?.Name}) missing from summons.json");
        }
    }
}

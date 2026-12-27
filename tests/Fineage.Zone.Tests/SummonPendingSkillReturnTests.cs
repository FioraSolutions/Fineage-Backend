using Fineage.Accounts;
using Fineage.Game.Services;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class SummonPendingSkillReturnTests
{
    const int X = 46045, Y = 41251, Z = -3440;
    const int Gremlin = 20001;
    const int DdmagicActionId = 47;
    static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Second_special_skill_while_first_pending_keeps_return_to_follow_flag()
    {
        var catalog = SummonCatalog.LoadDefault();
        var row = catalog.Actions.Find(DdmagicActionId)!;
        Assert.True(catalog.TryFindNpcForAction(row, 40, out int npcId, servitorOnly: true));
        int summonSkill = 0;
        foreach (var skill in catalog.All)
        {
            if (skill.Levels.Any(l => l.NpcId == npcId))
            {
                summonSkill = skill.SkillId;
                break;
            }
        }

        Assert.True(summonSkill > 0);
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: Geo.GeoEngine.Empty);
        var owner = await bench.EnterAsync("dbl", "Dbl",
            [new StoredItem(57, 1000, -1)], level: 40, x: X, y: Y, z: Z);
        var servitor = bench.World.SpawnServitor(owner.Player, summonSkill, 1)!;
        servitor.CurMp = servitor.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 400, Y, Z);
        mob.MaxHp = mob.CurHp = 80_000;
        owner.Session.SelectedTargetId = mob.ObjectId;
        Assert.Equal(0, servitor.Summon!.TargetId);
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, DdmagicActionId, false, false, Ct));
        Assert.True(servitor.Summon.PendingSkillId > 0);
        Assert.True(servitor.Summon.PendingSkillReturnToFollow);
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, DdmagicActionId, false, false, Ct));
        Assert.True(servitor.Summon.PendingSkillReturnToFollow);
    }
}
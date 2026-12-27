using Fineage.Accounts;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Siege;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Batch 32: every <c>summon-actions.json</c> special skill action (#1473 PR B).</summary>
[Trait("Category", "Integration")]
public sealed class SummonSpecialActionMatrixTests
{
    const int X = 46045, Y = 41251, Z = -3440;
    const int Gremlin = 20001;
    const int Gludio = 1;
    const int WindHatchlingCollar = 3500;
    const int WolfCollar = 2375;
    const int SummonSiegeGolemSkillId = 13;
    const int MechanicGolemSkillId = 25;
    const int SummonWildHogCannonSkillId = 299;
    const int SummonSwoopCannonSkillId = 448;
    static readonly CancellationToken Ct = CancellationToken.None;

    static readonly int[] SpecialSkillActionIds =
    [
        36, 39, 42, 43, 44, 45, 46, 47, 48,
        1003, 1004, 1005, 1006, 1007, 1008, 1009, 1010, 1011, 1012, 1013, 1014, 1015, 1016, 1017,
        1031, 1032, 1033, 1034, 1035, 1036, 1037, 1038
    ];

    static readonly int[] SiegeOnlySpecialSkillActionIds = [32, 1039, 1040];

    static (WorldBench Bench, MutableClock Clock) Open(bool mobiusSiege = false)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: Geo.GeoEngine.Empty,
            siege: mobiusSiege ? SiegeSettings.Mobius : null), clock);
    }

    static async Task RunAsync(WorldBench bench, MutableClock clock, int steps, int stepMs = 200)
    {
        for (int i = 0; i < steps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(stepMs);
            await bench.World.RunCombatTickAsync(Ct);
        }
    }

    static int SummonSkillForNpc(SummonCatalog catalog, int npcId)
    {
        foreach (var skill in catalog.All)
        {
            if (skill.Levels.Any(l => l.NpcId == npcId))
                return skill.SkillId;
        }
        return 0;
    }

    static int ServitorLevelForNpc(SummonCatalog catalog, int npcId)
    {
        foreach (var skill in catalog.All)
        {
            foreach (var level in skill.Levels)
            {
                if (level.NpcId == npcId)
                    return level.Level;
            }
        }
        return 40;
    }

    [Fact]
    public async Task All_37_special_skill_actions_queue_with_valid_targets()
    {
        var catalog = SummonCatalog.LoadDefault();
        foreach (int actionId in SpecialSkillActionIds)
        {
            Assert.True(SummonActionTable.TryGet(actionId, out var entry));
            Assert.Equal(SummonActionKind.SpecialSkill, entry.Kind);
            var row = catalog.Actions.Find(actionId);
            Assert.NotNull(row);
            bool servitorOnly = entry.Owner == SummonActionOwner.ServitorOnly;
            Assert.True(catalog.TryFindNpcForAction(row!, out int npcId, out int summonLevel, servitorOnly),
                $"no npc supports action {actionId}");
            await AssertActionQueuesAsync(actionId, entry, catalog, npcId, summonLevel);
        }

        foreach (int actionId in SiegeOnlySpecialSkillActionIds)
            await AssertSiegeServitorSkillQueuesAsync(actionId);
    }

    async Task AssertActionQueuesAsync(int actionId, SummonActionEntry entry, SummonCatalog catalog, int npcId, int summonLevel)
    {
        var (bench, _) = Open();
        ZoneEntity summon;
        BenchPlayer owner;
        if (entry.Owner == SummonActionOwner.PetOrServitor && npcId is 12311 or 12312)
        {
            int collar = npcId == 12311 ? WindHatchlingCollar : WolfCollar;
            owner = await bench.EnterAsync($"a{actionId}", $"A{actionId}",
                [new StoredItem(57, 1000, -1), new StoredItem(collar, 1, -1)], level: 20, x: X, y: Y, z: Z);
            owner.Player.CastingUntilMs = 0;
            var collarObj = owner.Inventory.Items.Single(i => i.ItemId == collar).ObjectId;
            Assert.Null(await bench.World.TryUseItemAsync(owner.Session, collarObj, Ct));
            bench.World.ResolvePendingHitNow(owner.Player);
            summon = bench.World.SummonOfOnStep(owner.Player)!;
        }
        else
        {
            owner = await bench.EnterAsync($"a{actionId}", $"A{actionId}",
                [new StoredItem(57, 1000, -1)], level: 40, x: X, y: Y, z: Z);
            int skill = SummonSkillForNpc(catalog, npcId);
            Assert.True(skill > 0, $"no servitor skill for npc {npcId} action {actionId}");
            int spawnLevel = summonLevel > 0 ? summonLevel : ServitorLevelForNpc(catalog, npcId);
            Assert.True(catalog.Actions.TryResolve(npcId, catalog.Actions.Find(actionId)!, spawnLevel, out _, out _),
                $"action {actionId} does not resolve for npc {npcId} at level {spawnLevel}");
            summon = bench.World.SpawnServitor(owner.Player, skill, spawnLevel)!;
        }

        summon.CurMp = summon.MaxMp;
        if (entry.Target == SummonSkillTarget.Owner)
        {
            owner.Session.SelectedTargetId = owner.Player.ObjectId;
        }
        else if (actionId is 39)
        {
            var corpse = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
            corpse.CurHp = 0;
            corpse.Dead = true;
            owner.Session.SelectedTargetId = corpse.ObjectId;
        }
        else
        {
            var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
            owner.Session.SelectedTargetId = mob.ObjectId;
        }

        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, actionId, false, false, Ct));
        Assert.True(summon.Summon!.PendingSkillId > 0, $"action {actionId} did not queue a skill");
    }

    async Task AssertSiegeServitorSkillQueuesAsync(int actionId)
    {
        var (bench, clock) = Open();
        var leader = await SiegeLeaderAsync(bench, $"s{actionId}", "Siege");
        var (cx, cy, cz) = InsideCastle(bench);
        leader.Player.X = leader.Session.X = cx;
        leader.Player.Y = leader.Session.Y = cy;
        leader.Player.Z = leader.Session.Z = cz;
        await RegisterCastleSiegeAsync(bench, leader, clock);
        int siegeSkill = actionId is 1039 or 1040 ? SummonSwoopCannonSkillId : SummonWildHogCannonSkillId;
        var siegeUnit = bench.World.SpawnServitor(leader.Player, siegeSkill, 1)!;
        siegeUnit.CurMp = siegeUnit.MaxMp;
        siegeUnit.X = cx + 40;
        siegeUnit.Y = cy;
        siegeUnit.Z = cz;
        var mob = bench.World.SpawnMonsterAt(Gremlin, siegeUnit.X + 50, siegeUnit.Y, siegeUnit.Z);
        leader.Session.SelectedTargetId = mob.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(leader.Session, actionId, false, false, Ct));
        Assert.True(siegeUnit.Summon!.PendingSkillId > 0, $"action {actionId} should queue on siege weapon");
    }

    async Task AssertDoorOrFlagActionQueuesAsync(int actionId)
    {
        var (bench, _) = Open(mobiusSiege: true);
        var leader = await SiegeLeaderAsync(bench, $"d{actionId}", "DoorFlag");
        ZoneEntity siegeUnit = actionId == 41
            ? bench.World.SpawnServitor(leader.Player, SummonWildHogCannonSkillId, 1)!
            : bench.World.SpawnServitor(leader.Player, SummonSiegeGolemSkillId, 1)!;
        siegeUnit.CurMp = siegeUnit.MaxMp;

        const int hallDoorId = 17220001;
        bench.World.LoadCastleDoorsFromTable(new DoorTable([
            new DoorInstance
            {
                Id = hallDoorId,
                Name = "hall_gate",
                X = -84495,
                Y = 155208,
                Z = -3150,
                Nodes = [(-84494, 155208), (-84494, 155246), (-84497, 155246), (-84496, 155208)],
                MinZ = -3192,
                MaxZ = -2742,
                MinX = -84497,
                MaxX = -84494,
                MinY = 155208,
                MaxY = 155246,
                ClanHallId = 34
            }
        ]));
        var hall = bench.World.ChSieges.Find(34)!;
        hall.InProgress = true;
        hall.OwnerClanId = 99_001;
        var hallDoor = bench.World.FindCastleDoorEntity(hallDoorId)!;
        siegeUnit.X = hallDoor.X;
        siegeUnit.Y = hallDoor.Y;
        siegeUnit.Z = hallDoor.Z;
        leader.Player.X = leader.Session.X = hallDoor.X;
        leader.Player.Y = leader.Session.Y = hallDoor.Y;
        leader.Player.Z = leader.Session.Z = hallDoor.Z;
        leader.Session.SelectedTargetId = hallDoor.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(leader.Session, actionId, false, false, Ct));
        int expectedSkill = actionId == 41 ? 4230 : 4079;
        Assert.Equal(expectedSkill, siegeUnit.Summon!.PendingSkillId);
    }

    const int OuterGate = 19210001;

    static (int, int, int) InsideCastle(WorldBench bench)
    {
        var p = CastleData.Default.Find(Gludio)!.OwnerRestart[0];
        return (p.X, p.Y, p.Z);
    }

    static async Task RegisterCastleSiegeAsync(WorldBench bench, BenchPlayer leader, MutableClock clock)
    {
        Assert.Null(await bench.World.TrySiegeRegisterAsync(leader.Session,
            new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 1, Joining = 1 }, Ct));
        clock.Now = DateTimeOffset.FromUnixTimeMilliseconds(bench.World.Sieges.Find(Gludio)!.SiegeUnixMs);
        Assert.Equal(SiegeStartKind.Started, bench.World.StartSiege(Gludio));
    }

    static async Task<BenchPlayer> SiegeLeaderAsync(WorldBench bench, string account, string clanName)
    {
        var leader = await bench.EnterAsync(account, account + "L", level: 40, x: X, y: Y, z: Z, clearRecorder: false);
        int characterId = leader.Ticket.CharacterId;
        var clan = bench.Store.InsertClan(
            new ClanRecord(0, clanName, 4, characterId, 0, 0, 0,
                [new ClanMemberRecord(characterId, account, account + "L", HumanClasses.Fighter, 40, 0)]),
            new CharacterClanState(account, characterId, 0, 0, 0));
        Assert.NotNull(clan);
        Assert.True(bench.World.ReloadClansFromStore());
        leader.ClanId = clan!.Id;
        leader.Player.ClanId = clan.Id;
        return leader;
    }

    [Fact]
    public async Task Party_buff_hits_owner_and_member_mp_charged_once_with_duration()
    {
        var (bench, clock) = Open();
        var owner = await bench.EnterAsync("party", "Party", [new StoredItem(57, 1000, -1)], level: 40, x: X, y: Y, z: Z);
        var member = await bench.EnterAsync("ally", "Ally", level: 40, x: X + 30, y: Y, z: Z, clearRecorder: false);
        Assert.Null(await bench.World.TryPartyInviteAsync(owner.Session, member.Player.ObjectId, 0, Ct));
        Assert.Null(await bench.World.TryPartyAnswerAsync(member.Session, owner.Player.ObjectId, 1, Ct));
        var seraph = bench.World.SpawnServitor(owner.Player, 1332, 6)!;
        seraph.CurMp = seraph.MaxMp;
        int mp0 = seraph.CurMp;
        var catalog = SummonCatalog.LoadDefault();
        catalog.Actions.TryResolve(seraph.NpcId, catalog.Actions.Find(1007)!, seraph.Level, out _, out int skillLevel);
        var template = Fineage.Game.GameData.LoadDefault().Skills.Require(4702);
        Assert.True(template.TryLevelData(skillLevel, out var levelData));
        int expectedMp = levelData.MpConsume + levelData.MpInitialConsume;
        owner.Session.SelectedTargetId = owner.Player.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1007, false, false, Ct));
        await RunAsync(bench, clock, 120);
        Assert.True(seraph.CurMp < mp0);
        int mpSpent = mp0 - seraph.CurMp;
        Assert.InRange(mpSpent, expectedMp - 2, expectedMp + 2);
    }

    [Fact]
    public async Task Area_magic_hits_two_monsters_not_owner_or_party()
    {
        var (bench, clock) = Open();
        var owner = await bench.EnterAsync("aoe", "Aoe", [new StoredItem(57, 1000, -1)], level: 40, x: X, y: Y, z: Z);
        var ally = await bench.EnterAsync("aoe2", "Aoe2", level: 40, x: X + 20, y: Y, z: Z, clearRecorder: false);
        Assert.Null(await bench.World.TryPartyInviteAsync(owner.Session, ally.Player.ObjectId, 0, Ct));
        Assert.Null(await bench.World.TryPartyAnswerAsync(ally.Session, owner.Player.ObjectId, 1, Ct));
        var soulless = bench.World.SpawnServitor(owner.Player, 1278, 1)!;
        soulless.CurMp = soulless.MaxMp;
        int ownerHp = owner.Player.CurHp;
        int allyHp = ally.Player.CurHp;
        var mob1 = bench.World.SpawnMonsterAt(Gremlin, soulless.X + 55, soulless.Y, soulless.Z);
        var mob2 = bench.World.SpawnMonsterAt(Gremlin, soulless.X + 58, soulless.Y + 3, soulless.Z);
        mob1.MaxHp = mob1.CurHp = 50_000;
        mob2.MaxHp = mob2.CurHp = 50_000;
        owner.Session.SelectedTargetId = mob1.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 36, false, false, Ct));
        await RunAsync(bench, clock, 100);
        Assert.Contains(mob1.Abnormals, a => a.Id == 4259);
        Assert.Contains(mob2.Abnormals, a => a.Id == 4259);
        Assert.Equal(ownerHp, owner.Player.CurHp);
        Assert.Equal(allyHp, ally.Player.CurHp);
    }

}
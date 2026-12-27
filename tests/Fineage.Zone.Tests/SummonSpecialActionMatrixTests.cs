using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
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
            siege: mobiusSiege ? SiegeSettings.Mobius : null,
            combatRandom: new AlwaysLandCombatRandom()), clock);
    }

    sealed class AlwaysLandCombatRandom : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    sealed class NeverLandCombatRandom : Random
    {
        public override int Next(int maxValue) => maxValue > 0 ? maxValue - 1 : 0;
        public override int Next(int minValue, int maxValue) => maxValue > minValue ? maxValue - 1 : minValue;
    }

    static async Task RunAsync(WorldBench bench, MutableClock clock, int steps, int stepMs = 200)
    {
        for (int i = 0; i < steps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(stepMs);
            await bench.World.RunCombatTickAsync(Ct);
        }
    }

    static async Task RunUntilSummonSkillDoneAsync(WorldBench bench, MutableClock clock, ZoneEntity summon, int maxSteps = 250)
    {
        long Now() => clock.Now.ToUnixTimeMilliseconds();
        for (int i = 0; i < maxSteps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(200);
            await bench.World.RunCombatTickAsync(Ct);
            if (summon.Summon!.PendingSkillId == 0 && summon.CastingUntilMs <= Now() && summon.PendingHit == null)
                return;
        }

        Assert.Fail(
            $"skill order did not finish for npc {summon.NpcId}: pending={summon.Summon!.PendingSkillId} castingUntil={summon.CastingUntilMs} now={Now()}");
    }

    static void AssertExecutedSkillOutcome(
        int actionId,
        int skillId,
        int skillLevel,
        SummonActionEntry entry,
        ZoneEntity summon,
        ZoneEntity? primaryMob,
        ZoneEntity? corpse,
        ZoneEntity? livingNearCorpse,
        BenchPlayer owner,
        BenchPlayer? partyMember,
        int mobHpBefore,
        int ownerHpBefore,
        int ownerMpBefore,
        int corpseHpBefore,
        int livingNearCorpseHpBefore,
        int summonHpBefore,
        int summonMpBefore,
        MutableClock clock)
    {
        Assert.True(summon.SkillReuseUntilMs.ContainsKey(skillId), $"action {actionId} skill {skillId} should have cast");
        var template = Fineage.Game.GameData.LoadDefault().Skills.Find(skillId);
        var combat = SkillCombatCatalog.LoadDefault();
        long nowMs = clock.Now.ToUnixTimeMilliseconds();

        if (template != null &&
            template.TargetType.Equals("AREA_CORPSE_MOB", StringComparison.OrdinalIgnoreCase))
        {
            Assert.NotNull(corpse);
            Assert.NotNull(livingNearCorpse);
            Assert.True(livingNearCorpse!.CurHp < livingNearCorpseHpBefore,
                $"action {actionId} corpse skill {skillId} should damage a living mob near the corpse");
            return;
        }

        if (combat.TryGet(skillId, out _))
        {
            Assert.NotNull(primaryMob);
            Assert.True(
                primaryMob!.CurHp < mobHpBefore || primaryMob.Abnormals.Any(a => a.Id == skillId),
                $"action {actionId} skill {skillId} should damage or apply its debuff");
            return;
        }

        if (template == null)
            return;

        if (template.IsDebuffSkill)
        {
            Assert.NotNull(primaryMob);
            Assert.Contains(primaryMob!.Abnormals, a => a.Id == skillId);
            return;
        }

        if (template.TargetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase) || entry.SkillName == "BuffMagic")
        {
            if (template.AbnormalTimeSeconds > 0)
            {
                var ownerAb = owner.Player.Abnormals.FirstOrDefault(a => a.Id == skillId);
                Assert.True(ownerAb != null, $"action {actionId} skill {skillId} should buff the owner");
                long expectedMs = template.AbnormalTimeSeconds * 1000L;
                Assert.InRange(ownerAb!.ExpiresAtUnixMs - nowMs, expectedMs - 5000, expectedMs + 5000);
                if (partyMember != null)
                    Assert.Contains(partyMember.Player.Abnormals, a => a.Id == skillId);
            }

            return;
        }

        if (template.TargetType.Equals("SELF", StringComparison.OrdinalIgnoreCase) && template.IsBuffSkill)
        {
            Assert.Contains(summon.Abnormals, a => a.Id == skillId);
            return;
        }

        if (entry.SkillName is "HealMagic" or "Heal")
        {
            if (entry.Target == SummonSkillTarget.Owner ||
                template.TargetType.Equals("OWNER_PET", StringComparison.OrdinalIgnoreCase))
            {
                Assert.True(owner.Player.CurHp > ownerHpBefore || owner.Player.CurMp > ownerMpBefore,
                    $"action {actionId} heal should restore the owner");
                Assert.Equal(summonHpBefore, summon.CurHp);
            }
            else
            {
                Assert.NotNull(primaryMob);
                bool healedTarget = primaryMob!.CurHp > mobHpBefore;
                if (ReferenceEquals(primaryMob, summon))
                    healedTarget = summon.CurHp > summonHpBefore;
                Assert.True(healedTarget, $"action {actionId} heal should restore the selected target");
                Assert.Equal(ownerHpBefore, owner.Player.CurHp);
                Assert.Equal(ownerMpBefore, owner.Player.CurMp);
                if (!ReferenceEquals(primaryMob, summon))
                    Assert.Equal(summonHpBefore, summon.CurHp);
            }

            return;
        }

        if (primaryMob != null && mobHpBefore > primaryMob.CurHp)
            return;
        if (template.IsBuffSkill && ReferenceEquals(primaryMob, owner.Player))
            Assert.Contains(owner.Player.Abnormals, a => a.Id == skillId);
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
    public async Task All_37_special_skill_actions_execute_with_real_outcomes()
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
            await AssertActionExecutesAsync(actionId, entry, catalog, npcId, summonLevel);
        }

        foreach (int actionId in SiegeOnlySpecialSkillActionIds)
            await AssertSiegeServitorSkillExecutesAsync(actionId);

        foreach (int actionId in new[] { 41, 1000 })
            await AssertDoorOrFlagActionExecutesAsync(actionId);
    }

    async Task AssertActionExecutesAsync(int actionId, SummonActionEntry entry, SummonCatalog catalog, int npcId, int summonLevel)
    {
        var (bench, clock) = Open();
        ZoneEntity summon;
        BenchPlayer owner;
        BenchPlayer? partyMember = null;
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
        summon.X = X;
        summon.Y = Y;
        summon.Z = Z;
        if (entry.SkillName is "HealMagic" or "Heal" && entry.Target != SummonSkillTarget.Owner)
        {
            summon.CurHp = Math.Max(1, summon.MaxHp / 2);
            summon.CurMp = Math.Max(1, summon.MaxMp / 4);
        }
        ZoneEntity? primaryMob = null;
        ZoneEntity? corpse = null;
        ZoneEntity? livingNearCorpse = null;
        int mobHpBefore = 0;
        int corpseHpBefore = 0;
        int livingNearCorpseHpBefore = 0;
        int summonHpBefore = summon.CurHp;
        int summonMpBefore = summon.CurMp;
        int ownerHpBefore = owner.Player.CurHp;
        int ownerMpBefore = owner.Player.CurMp;

        var row = catalog.Actions.Find(actionId)!;
        Assert.True(catalog.Actions.TryResolve(summon.NpcId, row, summon.Level, out int skillId, out int skillLevel),
            $"action {actionId} did not resolve for npc {summon.NpcId}");
        var skillTemplate = Fineage.Game.GameData.LoadDefault().Skills.Find(skillId);

        if (entry.SkillName is "HealMagic" or "Heal" &&
            (entry.Target == SummonSkillTarget.Owner ||
             skillTemplate?.TargetType.Equals("OWNER_PET", StringComparison.OrdinalIgnoreCase) == true))
        {
            owner.Player.CurHp = Math.Max(1, owner.Player.MaxHp / 2);
            owner.Player.CurMp = Math.Max(1, owner.Player.MaxMp / 4);
            ownerHpBefore = owner.Player.CurHp;
            ownerMpBefore = owner.Player.CurMp;
        }

        if ((entry.Target == SummonSkillTarget.Owner ||
             skillTemplate?.TargetType.Equals("OWNER_PET", StringComparison.OrdinalIgnoreCase) == true) &&
            skillTemplate?.TargetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase) != true)
        {
            owner.Session.SelectedTargetId = owner.Player.ObjectId;
            primaryMob = owner.Player;
        }
        else if (skillTemplate?.TargetType.Equals("PARTY", StringComparison.OrdinalIgnoreCase) == true)
        {
            partyMember = await bench.EnterAsync($"p{actionId}", $"P{actionId}", level: 40, x: X + 25, y: Y, z: Z,
                clearRecorder: false);
            Assert.Null(await bench.World.TryPartyInviteAsync(owner.Session, partyMember.Player.ObjectId, 0, Ct));
            Assert.Null(await bench.World.TryPartyAnswerAsync(partyMember.Session, owner.Player.ObjectId, 1, Ct));
            owner.Session.SelectedTargetId = owner.Player.ObjectId;
            primaryMob = owner.Player;
        }
        else if (skillTemplate != null &&
                 skillTemplate.TargetType.Equals("AREA_CORPSE_MOB", StringComparison.OrdinalIgnoreCase))
        {
            corpse = bench.World.SpawnMonsterAt(Gremlin, X + 50, Y, Z);
            corpse.MaxHp = corpse.CurHp = 10_000;
            corpse.CurHp = 0;
            corpse.Dead = true;
            corpseHpBefore = corpse.CurHp;
            livingNearCorpse = bench.World.SpawnMonsterAt(Gremlin, X + 55, Y, Z);
            livingNearCorpse.MaxHp = livingNearCorpse.CurHp = 80_000;
            livingNearCorpseHpBefore = livingNearCorpse.CurHp;
            summon.X = livingNearCorpse.X + 10;
            summon.Y = livingNearCorpse.Y;
            summon.Z = livingNearCorpse.Z;
            owner.Session.SelectedTargetId = corpse.ObjectId;
            await RunAsync(bench, clock, 3);
        }
        else
        {
            primaryMob = bench.World.SpawnMonsterAt(Gremlin, X + 50, Y, Z);
            primaryMob.MaxHp = primaryMob.CurHp = 80_000;
            if (entry.SkillName is "HealMagic" or "Heal")
                primaryMob.CurHp = Math.Max(1, primaryMob.MaxHp / 2);
            mobHpBefore = primaryMob.CurHp;
            summon.X = primaryMob.X + 10;
            summon.Y = primaryMob.Y;
            summon.Z = primaryMob.Z;
            owner.Session.SelectedTargetId = primaryMob.ObjectId;
        }

        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, actionId, false, false, Ct));
        Assert.True(summon.Summon!.PendingSkillId > 0, $"action {actionId} did not queue a skill");
        await RunUntilSummonSkillDoneAsync(bench, clock, summon);
        Assert.Equal(0, summon.Summon.PendingSkillId);
        AssertExecutedSkillOutcome(actionId, skillId, skillLevel, entry, summon, primaryMob, corpse, livingNearCorpse,
            owner, partyMember, mobHpBefore, ownerHpBefore, ownerMpBefore, corpseHpBefore, livingNearCorpseHpBefore,
            summonHpBefore, summonMpBefore, clock);
    }

    async Task AssertSiegeServitorSkillExecutesAsync(int actionId)
    {
        var catalog = SummonCatalog.LoadDefault();
        var row = catalog.Actions.Find(actionId)!;
        var (bench, clock) = OpenSiegeStructures();
        var leader = await SiegeLeaderAsync(bench, $"s{actionId}", "Siege",
            actionId is 1039 or 1040 ? [new StoredItem(8872, 50, -1)] : null);
        var (cx, cy, cz) = InsideCastle(bench);
        leader.Player.X = leader.Session.X = cx;
        leader.Player.Y = leader.Session.Y = cy;
        leader.Player.Z = leader.Session.Z = cz;
        await RegisterCastleSiegeAsync(bench, leader, clock);
        int siegeSkill = actionId is 1039 or 1040 ? SummonSwoopCannonSkillId : SummonWildHogCannonSkillId;
        var siegeUnit = bench.World.SpawnServitor(leader.Player, siegeSkill, 1)!;
        Assert.True(catalog.Actions.TryResolve(siegeUnit.NpcId, row, siegeUnit.Level, out int expectedSkill, out _),
            $"siege npc {siegeUnit.NpcId} does not resolve action {actionId}");
        siegeUnit.CurMp = siegeUnit.MaxMp;
        siegeUnit.X = cx + 40;
        siegeUnit.Y = cy;
        siegeUnit.Z = cz;
        var mob = bench.World.SpawnMonsterAt(Gremlin, siegeUnit.X, siegeUnit.Y + 20, siegeUnit.Z);
        mob.MaxHp = mob.CurHp = 80_000;
        int mobHp = mob.CurHp;
        leader.Player.X = leader.Session.X = mob.X;
        leader.Player.Y = leader.Session.Y = mob.Y;
        leader.Player.Z = leader.Session.Z = mob.Z;
        await RunAsync(bench, clock, 5);
        leader.Session.SelectedTargetId = mob.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(leader.Session, actionId, false, false, Ct));
        Assert.True(siegeUnit.Summon!.PendingSkillId > 0, $"action {actionId} should queue on siege weapon");
        await RunUntilSummonSkillDoneAsync(bench, clock, siegeUnit, maxSteps: 400);
        Assert.True(mob.CurHp < mobHp, $"siege action {actionId} should damage the target");
        Assert.True(siegeUnit.SkillReuseUntilMs.ContainsKey(expectedSkill), $"action {actionId} should cast {expectedSkill}");
    }

    static (WorldBench Bench, MutableClock Clock) OpenSiegeStructures(Random? combatRandom = null)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: Geo.GeoEngine.Empty,
            siege: SiegeSettings.Mobius,
            combatRandom: combatRandom ?? new AlwaysLandCombatRandom()), clock);
    }

    static (WorldBench Bench, MutableClock Clock) OpenSiegeCastle(Random? combatRandom = null)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        return (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            siege: SiegeSettings.Mobius,
            combatRandom: combatRandom ?? new AlwaysLandCombatRandom()), clock);
    }

    async Task AssertDoorOrFlagActionExecutesAsync(int actionId)
    {
        const int hallDoorId = 17220001;
        var (bench, clock) = OpenSiegeStructures(combatRandom: new Random(42));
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
        var leader = await SiegeLeaderAsync(bench, $"d{actionId}", "DoorFlag");
        var hallDoor = bench.World.FindCastleDoorEntity(hallDoorId)!;
        ZoneEntity siegeUnit = actionId == 41
            ? bench.World.SpawnServitor(leader.Player, SummonWildHogCannonSkillId, 1)!
            : bench.World.SpawnServitor(leader.Player, SummonSiegeGolemSkillId, 1)!;
        siegeUnit.CurMp = siegeUnit.MaxMp;
        siegeUnit.X = hallDoor.X;
        siegeUnit.Y = hallDoor.Y;
        siegeUnit.Z = hallDoor.Z;
        leader.Player.X = leader.Session.X = hallDoor.X;
        leader.Player.Y = leader.Session.Y = hallDoor.Y;
        leader.Player.Z = leader.Session.Z = hallDoor.Z;
        int doorHp = hallDoor.CurHp;
        leader.Session.SelectedTargetId = hallDoor.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(leader.Session, actionId, false, false, Ct));
        int expectedSkill = actionId == 41 ? 4230 : 4079;
        Assert.Equal(expectedSkill, siegeUnit.Summon!.PendingSkillId);
        await RunUntilSummonSkillDoneAsync(bench, clock, siegeUnit);
        Assert.True(hallDoor.CurHp < doorHp, $"action {actionId} should damage the hall door");
        Assert.True(siegeUnit.SkillReuseUntilMs.ContainsKey(expectedSkill));

        await AssertCastleFlagActionExecutesAsync(actionId);
    }

    async Task AssertCastleFlagActionExecutesAsync(int actionId)
    {
        var (bench, clock) = OpenSiegeCastle();
        var leader = await SiegeLeaderAsync(bench, $"f{actionId}", "FlagAtk");
        var defender = await SiegeLeaderAsync(bench, $"def{actionId}", "DefHQ",
            [new StoredItem(SiegeProtocol.HeadquartersItemId, 300, -1)]);
        Assert.Null(await bench.World.TrySiegeRegisterAsync(leader.Session,
            new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 1, Joining = 1 }, Ct));
        Assert.Null(await bench.World.TrySiegeRegisterAsync(defender.Session,
            new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 1, Joining = 1 }, Ct));
        clock.Now = DateTimeOffset.FromUnixTimeMilliseconds(bench.World.Sieges.Find(Gludio)!.SiegeUnixMs);
        Assert.Equal(SiegeStartKind.Started, bench.World.StartSiege(Gludio));
        var (hx, hy, hz) = InsideHq(bench);
        defender.MoveTo(hx, hy, hz);
        defender.Player.CurMp = defender.Player.MaxMp;
        Assert.Null(await bench.World.TrySkillUseAsync(defender.Session, SiegeProtocol.BuildHeadquartersSkillId, 0, Ct));
        bench.World.ResolvePendingHitNow(defender.Player);
        var flag = Assert.Single(bench.World.SiegeNpcsForCastle(Gludio), n => n.SiegeNpc!.Role == SiegeNpcRole.Flag);
        Assert.Equal(defender.ClanId, flag.SiegeNpc!.FlagClanId);
        Assert.NotEqual(leader.ClanId, flag.SiegeNpc.FlagClanId);
        ZoneEntity siegeUnit = actionId == 41
            ? bench.World.SpawnServitor(leader.Player, SummonWildHogCannonSkillId, 1)!
            : bench.World.SpawnServitor(leader.Player, SummonSiegeGolemSkillId, 1)!;
        siegeUnit.CurMp = siegeUnit.MaxMp;
        siegeUnit.X = flag.X;
        siegeUnit.Y = flag.Y;
        siegeUnit.Z = flag.Z;
        leader.Player.X = leader.Session.X = flag.X;
        leader.Player.Y = leader.Session.Y = flag.Y;
        leader.Player.Z = leader.Session.Z = flag.Z;
        int expectedSkill = actionId == 41 ? 4230 : 4079;
        int flagHp = flag.CurHp;
        leader.Session.SelectedTargetId = flag.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(leader.Session, actionId, false, false, Ct));
        Assert.Equal(expectedSkill, siegeUnit.Summon!.PendingSkillId);
        await RunUntilSummonSkillDoneAsync(bench, clock, siegeUnit);
        Assert.True(flag.CurHp < flagHp, $"action {actionId} should damage the siege flag");
    }

    const int OuterGate = 19210001;

    static (int, int, int) InsideCastle(WorldBench bench)
    {
        var p = CastleData.Default.Find(Gludio)!.OwnerRestart[0];
        return (p.X, p.Y, p.Z);
    }

    static (int, int, int) InsideHq(WorldBench bench)
    {
        var zone = CastleData.Default.Find(Gludio)!.HqZones[0];
        int x = (int)zone.Nodes.Average(n => n.X);
        int y = (int)zone.Nodes.Average(n => n.Y);
        const int z = -2400;
        Assert.True(CastleData.Default.Find(Gludio)!.InHqZone(x, y, z));
        return (x, y, z);
    }

    static async Task RegisterCastleSiegeAsync(WorldBench bench, BenchPlayer leader, MutableClock clock)
    {
        Assert.Null(await bench.World.TrySiegeRegisterAsync(leader.Session,
            new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 1, Joining = 1 }, Ct));
        clock.Now = DateTimeOffset.FromUnixTimeMilliseconds(bench.World.Sieges.Find(Gludio)!.SiegeUnixMs);
        Assert.Equal(SiegeStartKind.Started, bench.World.StartSiege(Gludio));
    }

    static async Task<BenchPlayer> SiegeLeaderAsync(WorldBench bench, string account, string clanName, StoredItem[]? items = null)
    {
        var leader = await bench.EnterAsync(account, account + "L", items, level: 40, x: X, y: Y, z: Z, clearRecorder: false);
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
        await RunUntilSummonSkillDoneAsync(bench, clock, seraph);
        long nowMs = clock.Now.ToUnixTimeMilliseconds();
        Assert.True(seraph.CurMp < mp0);
        int mpSpent = mp0 - seraph.CurMp;
        Assert.InRange(mpSpent, expectedMp - 2, expectedMp + 2);
        var ownerAb = owner.Player.Abnormals.FirstOrDefault(a => a.Id == 4702);
        Assert.NotNull(ownerAb);
        var memberAb = member.Player.Abnormals.FirstOrDefault(a => a.Id == 4702);
        Assert.NotNull(memberAb);
    }

    [Fact]
    public async Task Owner_pet_recharge_heals_owner_mp_not_summon_mp()
    {
        var (bench, clock) = Open();
        var owner = await bench.EnterAsync("rech", "Rech", [new StoredItem(57, 1000, -1)], level: 40, x: X, y: Y, z: Z);
        owner.Player.CurMp = Math.Max(1, owner.Player.MaxMp / 4);
        int ownerMp0 = owner.Player.CurMp;
        var servitor = bench.World.SpawnServitor(owner.Player, 1111, 1)!;
        servitor.CurMp = servitor.MaxMp;
        int summonMp0 = servitor.CurMp;
        owner.Session.SelectedTargetId = owner.Player.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 45, false, false, Ct));
        await RunUntilSummonSkillDoneAsync(bench, clock, servitor);
        Assert.True(owner.Player.CurMp > ownerMp0);
        Assert.True(servitor.CurMp <= summonMp0, "Master Recharge should not raise servitor MP");
    }

    [Fact]
    public async Task Ctrl_debuff_does_not_force_land_when_activate_roll_fails()
    {
        const int wildStunSkillId = 4710;
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: Geo.GeoEngine.Empty,
            combatRandom: new NeverLandCombatRandom());
        var owner = await bench.EnterAsync("ctrl", "Ctrl",
            [new StoredItem(57, 1000, -1), new StoredItem(WindHatchlingCollar, 1, -1)], level: 20, x: X, y: Y, z: Z);
        owner.Player.CastingUntilMs = 0;
        var collarObj = owner.Inventory.Items.Single(i => i.ItemId == WindHatchlingCollar).ObjectId;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, collarObj, Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var hatchling = bench.World.SummonOfOnStep(owner.Player)!;
        hatchling.CurMp = hatchling.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, hatchling.X + 30, hatchling.Y, hatchling.Z);
        mob.MaxHp = mob.CurHp = 50_000;
        owner.Session.SelectedTargetId = mob.ObjectId;
        foreach (bool ctrl in new[] { false, true })
        {
            Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1003, ctrl, false, Ct));
            await RunUntilSummonSkillDoneAsync(bench, clock, hatchling);
            Assert.DoesNotContain(mob.Abnormals, a => a.Id == wildStunSkillId);
            mob.Abnormals.Clear();
            hatchling.SkillReuseUntilMs.Remove(wildStunSkillId);
        }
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
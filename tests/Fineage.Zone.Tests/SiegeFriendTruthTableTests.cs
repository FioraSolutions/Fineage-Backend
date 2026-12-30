using Fineage.Accounts;
using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Siege;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius <c>Player.isSiegeFriend</c> and the siege branch of <c>Player.isAutoAttackable</c> on the pinned CT_0
/// source (<c>5c019037</c>, <c>entity/actor/Player.java:1558-1599</c> and <c>8344-8470</c>).
/// <para>
/// Mobius <c>Castle._isFirstMidVictory</c> starts <c>false</c> (<c>Castle.java:84</c>), flips to <c>true</c> when an
/// attacker takes the castle while the siege keeps running (<c>Siege.midVictory</c>, <c>Siege.java:452</c>) and is
/// cleared at the end (<c>Siege.java:335</c>).
/// </para>
/// <para>
/// Truth table for two players registered on the same running siege, judged from the attacker's position inside the
/// polygon: pre-mid attacker × attacker → friends; defender × defender → friends for the whole siege;
/// attacker × defender → never friends; post-mid attacker × attacker → friends only while the castle has no owner.
/// A player with no siege clan is never a siege friend, and nobody outside the polygon is.
/// </para>
/// </summary>
[Trait("Category", "Integration")]
public sealed class SiegeFriendTruthTableTests
{
    const int Gludio = 1;
    const int SysMsgSiegeFriend = 2158;
    static readonly CancellationToken Ct = CancellationToken.None;

    // ---- isSiegeFriend: the gate Creature.doAttack / Player.useMagic apply ----

    [Fact]
    public async Task Pre_mid_attackers_are_temporary_allies_because_the_flag_starts_false()
    {
        var b = await RunningAsync(attackers: 2);
        Assert.False(b.World.Sieges.Find(Gludio)!.FirstMidVictory);

        Assert.True(b.World.RefusesSiegeFriendlyFire(b.Attackers[0].Session, b.Attackers[0].Player, b.Attackers[1].Player));
        Assert.Contains(Lines(b), l => l.Id == SysMsgSiegeFriend);
        Assert.False(b.World.IsPlayerAutoAttackable(b.Attackers[0].Player, b.Attackers[1].Player));
    }

    [Fact]
    public async Task Pre_mid_defenders_are_allies_for_the_whole_siege()
    {
        var b = await RunningAsync(attackers: 2, defenders: 2);
        Assert.False(b.World.Sieges.Find(Gludio)!.FirstMidVictory);

        Assert.True(b.World.RefusesSiegeFriendlyFire(b.Defenders[0].Session, b.Defenders[0].Player, b.Defenders[1].Player));
        Assert.Contains(Lines(b), l => l.Id == SysMsgSiegeFriend);
        Assert.False(b.World.IsPlayerAutoAttackable(b.Defenders[0].Player, b.Defenders[1].Player));
    }

    [Fact]
    public async Task Attacker_and_defender_are_enemies_at_every_stage()
    {
        var b = await RunningAsync(attackers: 2, defenders: 1);
        var attacker = b.Attackers[0];
        var defender = b.Defenders[0];
        Assert.False(b.World.Sieges.Find(Gludio)!.FirstMidVictory);

        Assert.False(b.World.RefusesSiegeFriendlyFire(attacker.Session, attacker.Player, defender.Player));
        Assert.False(b.World.RefusesSiegeFriendlyFire(defender.Session, defender.Player, attacker.Player));
        Assert.True(b.World.IsPlayerAutoAttackable(attacker.Player, defender.Player));
        Assert.True(b.World.IsPlayerAutoAttackable(defender.Player, attacker.Player));
    }

    [Fact]
    public async Task Post_mid_the_capturing_attacker_and_the_remaining_one_are_enemies()
    {
        var b = await RunningAsync(attackers: 2);
        Assert.Null(b.World.CaptureCastle(b.Attackers[0].ClanId));
        var siege = b.World.Sieges.Find(Gludio)!;
        Assert.True(siege.FirstMidVictory);
        Assert.Equal(b.Attackers[0].ClanId, siege.OwnerClanId);
        Assert.True(siege.InProgress);
        // Mobius Siege.midVictory teleports every remaining attacker to its flag / town, so walk back in.
        ParkInside(b, b.Attackers[0]);
        ParkInside(b, b.Attackers[1]);
        b.Rec.Calls.Clear();

        Assert.False(b.World.RefusesSiegeFriendlyFire(b.Attackers[0].Session, b.Attackers[0].Player, b.Attackers[1].Player));
        Assert.False(b.World.RefusesSiegeFriendlyFire(b.Attackers[1].Session, b.Attackers[1].Player, b.Attackers[0].Player));
        Assert.DoesNotContain(Lines(b), l => l.Id == SysMsgSiegeFriend);
        Assert.True(b.World.IsPlayerAutoAttackable(b.Attackers[1].Player, b.Attackers[0].Player));
    }

    [Fact]
    public async Task Two_remaining_attackers_fight_each_other_after_the_capture()
    {
        var b = await RunningAsync(attackers: 3);
        Assert.Null(b.World.CaptureCastle(b.Attackers[0].ClanId));
        var siege = b.World.Sieges.Find(Gludio)!;
        Assert.True(siege.FirstMidVictory);
        Assert.True(siege.InProgress);
        var (a2, a3) = (b.Attackers[1], b.Attackers[2]);
        ParkInside(b, a2);
        ParkInside(b, a3);

        // The two clans that did not capture are still attackers: after the mid victory they are no longer allies.
        Assert.False(b.World.RefusesSiegeFriendlyFire(a2.Session, a2.Player, a3.Player));
        Assert.False(b.World.RefusesSiegeFriendlyFire(a3.Session, a3.Player, a2.Player));
        Assert.True(b.World.IsPlayerAutoAttackable(a2.Player, a3.Player));
        Assert.True(b.World.IsPlayerAutoAttackable(a3.Player, a2.Player));
    }

    [Fact]
    public async Task Post_mid_the_friend_branch_needs_an_unowned_castle()
    {
        var b = await RunningAsync(attackers: 2);
        var siege = b.World.Sieges.Find(Gludio)!;
        // Mobius tail: `if (_siegeState == 1) { ... return castle.getOwner() == null; }`. A mid victory always leaves
        // an owner in the normal flow (Castle.setOwner runs midVictory), so this branch is what Mobius would answer
        // if the owner clan left mid-fight: attackers stay temporary allies.
        siege.FirstMidVictory = true;
        siege.OwnerClanId = 0;
        b.Rec.Calls.Clear();

        Assert.True(b.World.RefusesSiegeFriendlyFire(b.Attackers[0].Session, b.Attackers[0].Player, b.Attackers[1].Player));
        Assert.Contains(Lines(b), l => l.Id == SysMsgSiegeFriend);
    }

    [Fact]
    public async Task A_player_without_a_siege_clan_is_never_a_siege_friend()
    {
        var b = await RunningAsync(attackers: 2);
        var a1 = b.Attackers[0];
        var neutral = await b.Bench.EnterAsync("neutral", "Neutral", level: 40, clearRecorder: false);
        Assert.Equal(0, neutral.ClanId);
        neutral.MoveTo(a1.Player.X, a1.Player.Y, a1.Player.Z);
        b.Rec.Calls.Clear();

        Assert.False(b.World.RefusesSiegeFriendlyFire(neutral.Session, neutral.Player, a1.Player));
        Assert.False(b.World.RefusesSiegeFriendlyFire(a1.Session, a1.Player, neutral.Player));
        Assert.DoesNotContain(Lines(b), l => l.Id == SysMsgSiegeFriend);
    }

    [Fact]
    public async Task Outside_the_siege_polygon_nobody_is_a_siege_friend()
    {
        var b = await RunningAsync(attackers: 2);
        // Mobius: `(_siegeState == 0) || !isInsideZone(ZoneId.SIEGE)` → false.
        b.Attackers[0].MoveTo(0, 0, 0);
        b.Attackers[1].MoveTo(40, 0, 0);
        Assert.Equal(0, b.World.SiegeAreas.CastleAt(b.Attackers[0].Player.X, b.Attackers[0].Player.Y, b.Attackers[0].Player.Z));
        b.Rec.Calls.Clear();

        Assert.False(b.World.RefusesSiegeFriendlyFire(b.Attackers[0].Session, b.Attackers[0].Player, b.Attackers[1].Player));
        Assert.DoesNotContain(Lines(b), l => l.Id == SysMsgSiegeFriend);
    }

    // ---- the attack packet path ----

    [Fact]
    public async Task Attack_on_a_pre_mid_attacker_ally_is_refused_with_2158_and_no_swing()
    {
        var b = await RunningAsync(attackers: 2);
        b.Rec.Calls.Clear();
        int hp = b.Attackers[1].Player.CurHp;

        // Mobius select-then-attack: first packet selects the ally; the refusal is on the forced swing.
        Assert.Null(await b.World.TryAttackAsync(b.Attackers[0].Session, b.Attackers[1].ObjectId, Ct, forced: true));
        Assert.Null(await b.World.TryAttackAsync(b.Attackers[0].Session, b.Attackers[1].ObjectId, Ct, forced: true));
        Assert.Contains(Lines(b), l => l.Id == SysMsgSiegeFriend);
        Assert.Equal(hp, b.Attackers[1].Player.CurHp);
        Assert.Equal(0, b.Attackers[0].Player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Post_mid_attackers_land_hits_after_the_capture()
    {
        var b = await RunningAsync(attackers: 3);
        Assert.Null(b.World.CaptureCastle(b.Attackers[0].ClanId));
        var (a1, a2) = (b.Attackers[0], b.Attackers[1]);
        ParkInside(b, a1);
        ParkInside(b, a2);
        MakeVisible(b, a1, a2);
        b.Rec.Calls.Clear();

        // A hit on a player lands on the CP bar first (TargetDamage.Split with cpAbsorbs), so measure the combined
        // CP+HP pool the way the HP bar above it moves.
        int pool = a2.Player.CurCp + a2.Player.CurHp;
        for (int i = 0; i < 30 && a2.Player.CurCp + a2.Player.CurHp >= pool; i++)
        {
            Assert.Null(await b.World.TryAttackAsync(a1.Session, a2.ObjectId, Ct, forced: true));
            b.Clock.Now = b.Clock.Now.AddMilliseconds(3_000);
            await b.World.RunPlayerCombatTickAsync(Ct);
        }

        Assert.True(a2.Player.CurCp + a2.Player.CurHp < pool);
        Assert.DoesNotContain(Lines(b), l => l.Id == SysMsgSiegeFriend);
    }

    // ---- first-mid-victory lifecycle ----

    [Fact]
    public async Task The_flag_starts_false_flips_on_capture_and_clears_at_the_end()
    {
        var b = await RunningAsync(attackers: 2);
        var siege = b.World.Sieges.Find(Gludio)!;
        Assert.False(siege.FirstMidVictory);

        Assert.Null(b.World.CaptureCastle(b.Attackers[0].ClanId));
        Assert.True(siege.FirstMidVictory);

        Assert.Null(b.World.EndSiege(Gludio));
        Assert.False(siege.FirstMidVictory);
    }

    // ---- helpers ----

    static List<SystemMessageMsg> Lines(SiegeBench b) =>
        b.Bench.Rec.Of("FanoutSystemMessage").Select(args => (SystemMessageMsg)args[1]!).ToList();

    /// <summary>
    /// A Gludio siege with <paramref name="attackers"/> attacker clans (and optionally an owner plus approved
    /// defender clans), already running, with everybody standing inside the castle polygon.
    /// </summary>
    static async Task<SiegeBench> RunningAsync(int attackers, int defenders = 0)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, siege: SiegeSettings.Mobius, clock: () => clock.Now);
        var siege = bench.World.Sieges.Find(Gludio)!;
        siege.SiegeUnixMs = clock.Now.AddDays(2).ToUnixTimeMilliseconds();
        siege.RegistrationClosed = false;

        BenchPlayer? owner = null;
        var defendersList = new List<BenchPlayer>();
        if (defenders > 0)
        {
            owner = await ClanLeaderAsync(bench, "owner", "Owners");
            Assert.True(bench.World.Sieges.TryAdoptOwner(Gludio, owner.ClanId));
            for (int i = 0; i < defenders; i++)
            {
                var d = await ClanLeaderAsync(bench, "def" + i, "Defenders" + i);
                Assert.Null(await bench.World.TrySiegeRegisterAsync(d.Session,
                    new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 0, Joining = 1 }, Ct));
                Assert.Null(await bench.World.TrySiegeAnswerAsync(owner.Session, new SiegeDefenderAnswerRequestMsg
                {
                    CastleId = Gludio,
                    ClanId = d.ClanId,
                    Approved = 1
                }, Ct));
                defendersList.Add(d);
            }
        }

        var attackerList = new List<BenchPlayer>();
        for (int i = 0; i < attackers; i++)
        {
            var a = await ClanLeaderAsync(bench, "atk" + i, "Atk" + i);
            Assert.Null(await bench.World.TrySiegeRegisterAsync(a.Session,
                new SiegeRegisterRequestMsg { CastleId = Gludio, Attacker = 1, Joining = 1 }, Ct));
            attackerList.Add(a);
        }

        Assert.Equal(SiegeStartKind.Started, bench.World.StartSiege(Gludio));
        var result = new SiegeBench(bench, clock, attackerList.ToArray(), defendersList.ToArray());
        foreach (var p in attackerList.Concat(defendersList))
            ParkInside(result, p);
        if (owner != null)
            ParkInside(result, owner);
        Assert.True(result.World.Sieges.Find(Gludio)!.InProgress);
        return result;
    }

    static void ParkInside(SiegeBench b, BenchPlayer player)
    {
        var spot = CastleData.Default.Find(Gludio)!.OwnerRestart[0];
        Assert.Equal(Gludio, b.World.SiegeAreas.CastleAt(spot.X, spot.Y, spot.Z));
        player.MoveTo(spot.X, spot.Y, spot.Z);
    }

    /// <summary>
    /// MoveTo bypasses the AOI sweep, so the knownlist and the AOI both have to learn the two pawns are here and
    /// see each other: <c>ZoneWorldCombat.VisibleTo</c> refuses a swing between players that are not in each other's
    /// knownlist.
    /// </summary>
    static void MakeVisible(SiegeBench b, BenchPlayer a, BenchPlayer other)
    {
        b.World.EnterAoi(a.ObjectId, a.Player.X, a.Player.Y);
        b.World.EnterAoi(other.ObjectId, other.Player.X, other.Player.Y);
        if (!a.Player.Knownlist.Contains(other.ObjectId))
            a.Player.Knownlist.Add(other.ObjectId);
        if (!other.Player.Knownlist.Contains(a.ObjectId))
            other.Player.Knownlist.Add(a.ObjectId);
    }

    static async Task<BenchPlayer> ClanLeaderAsync(WorldBench bench, string account, string clanName)
    {
        BenchPlayer leader = await bench.EnterAsync(account, account + "L", level: 40, x: 0, y: 0, z: 0, clearRecorder: false);
        int characterId = leader.Ticket.CharacterId;
        var clan = bench.Store.InsertClan(
            new ClanRecord(0, clanName, 4, characterId, 0, 0, 0,
                [new ClanMemberRecord(characterId, account, account + "L", HumanClasses.Fighter, 40, 0)]),
            new CharacterClanState(account, characterId, 0, 0, 0));
        Assert.NotNull(clan);
        Assert.True(bench.World.ReloadClansFromStore());
        leader.ClanId = clan!.Id;
        return leader;
    }

    sealed record SiegeBench(WorldBench Bench, MutableClock Clock, BenchPlayer[] Attackers, BenchPlayer[] Defenders)
    {
        public ZoneWorld World => Bench.World;
        public NetBridgeRecorder Rec => Bench.Rec;
    }
}

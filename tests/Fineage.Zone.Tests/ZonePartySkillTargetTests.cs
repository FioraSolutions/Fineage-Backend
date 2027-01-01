using Fineage.Protocol;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>TARGET_PARTY</c> / <c>TARGET_PARTY_MEMBER</c> friendly buff fan-out (P0-1 PR 1).
/// </summary>
public sealed class ZonePartySkillTargetTests
{
    const int SongOfWind = 268;
    const int HolyWeapon = 1043;
    const int SeraphNpcId = 1332;
    const int X = 49_000, Y = 50_000, Z = -3_000;
    static readonly CancellationToken Ct = CancellationToken.None;

    static void Grant(NetTestKit kit, ZoneEntity player, int skillId, int level = 1, int mp = 500)
    {
        player.KnownSkills[skillId] = level;
        player.CurMp = mp;
        player.CastingUntilMs = 0;
        var template = kit.Game.Skills.Require(skillId);
        Assert.True(template.TryLevelData(level, out _));
    }

    static async Task<(ZoneSession LeaderS, ZoneEntity Leader, ZoneSession MateS, ZoneEntity Mate)> PartyPairAsync(
        NetTestKit kit, int mateDx = 40)
    {
        var (leaderS, leader) = await kit.EnterAsync(classId: 10, level: 46, x: X, y: Y, z: Z);
        var (mateS, mate) = await kit.EnterAsync(classId: 10, level: 46, x: X + mateDx, y: Y, z: Z);
        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, mate.ObjectId, 0, Ct));
        Assert.Null(await kit.World.TryPartyAnswerAsync(mateS, leader.ObjectId, 1, Ct));
        return (leaderS, leader, mateS, mate);
    }

    [Fact]
    public async Task Party_song_fanout_buffs_in_range_member_once_mp_and_flags_pvp_on_purple_mate()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderS, leader, _, mate) = await PartyPairAsync(kit);
        mate.PvpFlagged = true;
        Grant(kit, leader, SongOfWind);
        int mp0 = leader.CurMp;
        var template = kit.Game.Skills.Require(SongOfWind);
        Assert.True(template.TryLevelData(1, out var levelData));
        int expectedMp = levelData.MpConsume + levelData.MpInitialConsume;

        Assert.Null(await kit.World.TrySkillUseAsync(leaderS, SongOfWind, 0, Ct));
        await kit.World.CompleteCastNowAsync(leaderS);

        Assert.Contains(leader.Abnormals, a => a.Id == SongOfWind);
        Assert.Contains(mate.Abnormals, a => a.Id == SongOfWind);
        int spent = mp0 - leader.CurMp;
        Assert.InRange(spent, expectedMp - 1, expectedMp + 1);
        Assert.True(leader.PvpFlagged, "supporting a flagged party mate should flag the caster (aCis checkPvpSkill / updatePvPStatus)");
    }

    [Fact]
    public async Task Party_song_flags_caster_when_supporting_karma_mate()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderS, leader, _, mate) = await PartyPairAsync(kit);
        mate.Karma = 3;
        Grant(kit, leader, SongOfWind);

        Assert.Null(await kit.World.TrySkillUseAsync(leaderS, SongOfWind, 0, Ct));
        await kit.World.CompleteCastNowAsync(leaderS);

        Assert.Contains(mate.Abnormals, a => a.Id == SongOfWind);
        Assert.True(leader.PvpFlagged, "supporting a chaotic (karma) party mate should flag the caster");
    }

    [Fact]
    public async Task Party_song_skips_out_of_range_and_dead_members()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderS, leader, _, nearMate) = await PartyPairAsync(kit, mateDx: 40);
        nearMate.Dead = true;
        nearMate.CurHp = 0;

        var (_, farMate) = await kit.EnterAsync(classId: 10, level: 46, x: X + 2_500, y: Y, z: Z);
        Assert.Null(await kit.World.TryPartyInviteAsync(leaderS, farMate.ObjectId, 0, Ct));
        Assert.Null(await kit.World.TryPartyAnswerAsync(farMate.Session!, leader.ObjectId, 1, Ct));

        Grant(kit, leader, SongOfWind);
        Assert.Null(await kit.World.TrySkillUseAsync(leaderS, SongOfWind, 0, Ct));
        await kit.World.CompleteCastNowAsync(leaderS);

        Assert.Contains(leader.Abnormals, a => a.Id == SongOfWind);
        Assert.DoesNotContain(nearMate.Abnormals, a => a.Id == SongOfWind);
        Assert.DoesNotContain(farMate.Abnormals, a => a.Id == SongOfWind);
    }

    [Fact]
    public async Task Party_song_includes_living_servitor_in_radius()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderS, leader, _, mate) = await PartyPairAsync(kit);
        var servitor = kit.World.SpawnServitor(mate, SeraphNpcId, 6)!;
        servitor.X = mate.X + 20;
        servitor.Y = mate.Y;
        servitor.Z = mate.Z;
        Grant(kit, leader, SongOfWind);

        Assert.Null(await kit.World.TrySkillUseAsync(leaderS, SongOfWind, 0, Ct));
        await kit.World.CompleteCastNowAsync(leaderS);

        Assert.Contains(mate.Abnormals, a => a.Id == SongOfWind);
        Assert.Contains(servitor.Abnormals, a => a.Id == SongOfWind);
    }

    [Fact]
    public async Task Party_member_target_buffs_selected_mate_not_solo_self_only()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderS, leader, _, mate) = await PartyPairAsync(kit);
        Grant(kit, leader, HolyWeapon);
        leaderS.SelectedTargetId = mate.ObjectId;

        Assert.Null(await kit.World.TrySkillUseAsync(leaderS, HolyWeapon, mate.ObjectId, Ct));
        await kit.World.CompleteCastNowAsync(leaderS);

        Assert.Contains(mate.Abnormals, a => a.Id == HolyWeapon);
        Assert.DoesNotContain(leader.Abnormals, a => a.Id == HolyWeapon);
    }

    [Fact]
    public async Task Party_member_refuses_non_party_player()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (leaderS, leader, _, _) = await PartyPairAsync(kit);
        var (_, outsider) = await kit.EnterAsync(classId: 10, level: 46, x: X + 80, y: Y, z: Z);
        Grant(kit, leader, HolyWeapon);
        leaderS.SelectedTargetId = outsider.ObjectId;

        Assert.Null(await kit.World.TrySkillUseAsync(leaderS, HolyWeapon, outsider.ObjectId, Ct));
        Assert.False(leader.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds());
        Assert.Empty(leader.Abnormals);
        Assert.Empty(outsider.Abnormals);
    }

}
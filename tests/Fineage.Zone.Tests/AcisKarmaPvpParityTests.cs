using Fineage.Game;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis 382 PvP timers and karma formulas wired through <see cref="ZoneWorld"/>.</summary>
public sealed class AcisKarmaPvpParityTests
{
    static readonly KarmaLossCatalog Modifiers = KarmaLossCatalog.LoadDefault();

    [Fact]
    public void Pvp_timings_match_acis_config_defaults()
    {
        Assert.Equal(AcisPvpKarmaDefaults.PvpNormalTimeMs, ZoneWorld.PvpNormalTimeMs);
        Assert.Equal(AcisPvpKarmaDefaults.PvpVsPvpTimeMs, ZoneWorld.PvpVsPvpTimeMs);
        Assert.Equal(AcisPvpKarmaDefaults.PvpBlinkMs, ZoneWorld.PvpBlinkMs);
        Assert.Equal(15_000, ZoneWorld.PvpNormalTimeMs);
        Assert.Equal(30_000, ZoneWorld.PvpVsPvpTimeMs);
        Assert.Equal(5_000, ZoneWorld.PvpBlinkMs);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(99)]
    [InlineData(100)]
    [InlineData(180)]
    public void CalculateKarmaGain_tracks_oracle(int pkCount)
    {
        Assert.Equal(
            AcisKarmaPvpOracle.KarmaGain(pkCount, isSummon: false),
            ZoneWorld.CalculateKarmaGain(pkCount, isSummon: false));
    }

    [Fact]
    public async Task First_pk_kill_grants_240_karma_after_increment()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (_, killer) = await kit.EnterAsync(classId: 54, race: 4);
        var (_, victim) = await kit.EnterAsync(classId: 54, race: 4, x: killer.X + 20, y: killer.Y, z: killer.Z);

        kit.World.UpdatePvPKarmaOnKill(killer, victim);
        Assert.Equal(240, killer.Karma);
        Assert.Equal(1, killer.PkKills);
    }

    [Fact]
    public async Task Pvp_flag_refresh_overwrites_timer_and_exits_blink_window()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (_, attacker) = await kit.EnterAsync(classId: 54, race: 4);
        var (_, victim) = await kit.EnterAsync(classId: 54, race: 4, x: attacker.X + 20, y: attacker.Y, z: attacker.Z);
        long now = kit.Now.ToUnixTimeMilliseconds();
        attacker.PvpFlagged = true;
        attacker.PvpFlagBlink = true;
        attacker.PvpFlagUntilMs = now + 2_000;

        kit.World.UpdatePvPStatusOnHit(attacker, victim);

        Assert.True(attacker.PvpFlagged);
        Assert.False(attacker.PvpFlagBlink, "refresh past blink window turns blinking off");
        Assert.True(attacker.PvpFlagUntilMs >= now + ZoneWorld.PvpNormalTimeMs - 50);
    }

    [Fact]
    public async Task Second_hit_on_flagged_player_uses_pvp_timer_duration()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (_, attacker) = await kit.EnterAsync(classId: 54, race: 4);
        var (_, victim) = await kit.EnterAsync(classId: 54, race: 4, x: attacker.X + 20, y: attacker.Y, z: attacker.Z);
        victim.PvpFlagged = true;
        long now = kit.Now.ToUnixTimeMilliseconds();
        victim.PvpFlagUntilMs = now + 1_000;

        kit.World.UpdatePvPStatusOnHit(attacker, victim);

        Assert.True(attacker.PvpFlagged);
        Assert.True(attacker.PvpFlagUntilMs >= now + ZoneWorld.PvpVsPvpTimeMs - 50);
    }

    [Fact]
    public async Task Karma_wash_clamps_to_zero_and_clears_chaotic_nameplate()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SpawnCatalog.LoadDefault(), "elven_starting");
        var (_, player) = await kit.EnterAsync();
        player.Karma = 50;
        long hugeExp = 10_000_000;

        kit.World.ApplyQuestExp(player, hugeExp, 0);

        Assert.Equal(0, player.Karma);
        Assert.Equal(0, kit.Store.FindById(player.Session!.Account, player.ObjectId)!.Karma);
    }

    [Fact]
    public void CalculateKarmaLost_matches_oracle_without_rate_xp()
    {
        double mod = Modifiers.ModifierForLevel(20);
        long exp = 50_000;
        Assert.Equal(
            AcisKarmaPvpOracle.KarmaLostCapped(10_000, 20, exp, Modifiers),
            ZoneWorld.CalculateKarmaLost(10_000, exp, mod));
    }
}
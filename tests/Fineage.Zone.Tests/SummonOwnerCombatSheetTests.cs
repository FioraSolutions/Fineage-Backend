using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Owner <see cref="SummonInfoNetMsg"/> combat stats use the same fold as melee/skill combat
/// (pinned aCis <c>PetInfo</c> / <c>getPAtk(null)</c>…<c>getStat().getMoveSpeed()</c>).
/// </summary>
public sealed class SummonOwnerCombatSheetTests
{
    const int SummonKat = 1111;
    const int X = 46045, Y = 41251, Z = -3440;

    static SummonInfoNetMsg LastInfo(WorldBench bench) =>
        (SummonInfoNetMsg)bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSummonInfo)).Last()[1]!;

    [Fact]
    public async Task SummonInfo_pAtk_reflects_buff_and_reverts_after_abnormal_expires()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now);
        var owner = await bench.EnterAsync("owner", "Owner",
            [new StoredItem(57, 1000, -1), new StoredItem(1458, 10, -1)],
            level: 40, x: X, y: Y, z: Z);
        owner.Player.KnownSkills[SummonKat] = 1;
        owner.Player.CurMp = owner.Player.MaxMp = 2000;
        Assert.Null(await bench.World.TrySkillUseAsync(owner.Session, SummonKat, 0, CancellationToken.None));
        bench.World.ResolvePendingHitNow(owner.Player);
        var kat = bench.World.SummonOfOnStep(owner.Player);
        Assert.NotNull(kat);

        var sheetBase = bench.World.BuildSummonOwnerCombatSheet(kat!);
        int basePAtk = sheetBase.PAtk;

        const int might = 1068;
        var mightTpl = bench.Game.Skills.Require(might);
        Assert.True(mightTpl.TryLevelData(1, out var mightLv));
        bench.Rec.Calls.Clear();
        Assert.True(bench.World.ApplyAbnormalFromSkill(mightTpl, mightLv, kat!, force: true));

        var sheetBuffed = bench.World.BuildSummonOwnerCombatSheet(kat!);
        int buffedPAtk = LastInfo(bench).PAtk;
        Assert.Equal(sheetBuffed.PAtk, buffedPAtk);
        Assert.True(buffedPAtk > basePAtk);

        int durationSec = mightTpl.AbnormalTimeSeconds;
        clock.Now = clock.Now.AddSeconds(durationSec + 1);
        bench.Rec.Calls.Clear();
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);

        var sheetAfter = bench.World.BuildSummonOwnerCombatSheet(kat!);
        int afterPAtk = LastInfo(bench).PAtk;
        Assert.Equal(sheetAfter.PAtk, afterPAtk);
        Assert.Equal(basePAtk, afterPAtk);
    }

    [Fact]
    public async Task BuildSummonOwnerCombatSheet_matches_melee_roll_pAtk_channel()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var owner = await bench.EnterAsync("atk", "Atk",
            [new StoredItem(57, 1000, -1), new StoredItem(1458, 10, -1)],
            level: 40, x: X, y: Y, z: Z);
        owner.Player.KnownSkills[SummonKat] = 1;
        Assert.Null(await bench.World.TrySkillUseAsync(owner.Session, SummonKat, 0, CancellationToken.None));
        bench.World.ResolvePendingHitNow(owner.Player);
        var kat = bench.World.SummonOfOnStep(owner.Player)!;

        var sheet = bench.World.BuildSummonOwnerCombatSheet(kat);
        double combatPAtk = bench.World.StatMods(kat).Apply(CombatStat.PAtk, kat.PAtk);
        Assert.Equal((int)Math.Round(combatPAtk), sheet.PAtk);
    }
}
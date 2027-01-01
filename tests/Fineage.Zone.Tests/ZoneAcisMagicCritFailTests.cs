using System.Text.Json;
using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis C6 <c>calcMagicSuccess</c> / <c>calcMCrit</c> / <c>calcMagicDam</c> (pinned oracle).</summary>
public sealed class ZoneAcisMagicCritFailTests
{
    static readonly JsonDocument Goldens = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(RepoRoot(), "data", "acis-magic-goldens.json")));

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            if (File.Exists(Path.Combine(dir, "Fineage.Backend.sln")) || File.Exists(Path.Combine(dir, "data", "acis-magic-goldens.json")))
                return dir;
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }
        throw new InvalidOperationException("repo root not found");
    }

    sealed class Seq(params int[] values) : Random
    {
        int _i;
        public override int Next(int maxValue) => values[_i++ % values.Length] % Math.Max(1, maxValue);
    }

    sealed class AcisMagicRng(int mcritRoll, int successRoll, int? secondSuccessRoll = null, int randomRoll = 0)
        : Random
    {
        int _successRolls;
        int _random;

        public override int Next(int maxValue)
        {
            if (maxValue == 1000)
                return mcritRoll % maxValue;
            if (maxValue == 10_000)
            {
                if (_successRolls == 0)
                {
                    _successRolls++;
                    return successRoll % maxValue;
                }
                return (secondSuccessRoll ?? successRoll) % maxValue;
            }
            // weapon random spread
            return randomRoll % maxValue;
        }
    }

    static ZoneCombat.AcisMagicRollRequest BaseRequest(
        bool casterIsPlayer = true,
        int mCrit = 10,
        int targetLevel = 40,
        int attackerLevel = 40,
        int magicLevel = 40,
        int levelDepend = 0,
        bool weaponPenalty = false) =>
        new(100, 50, 20, attackerLevel, targetLevel, magicLevel, levelDepend, mCrit, casterIsPlayer, weaponPenalty);

    [Fact]
    public void Golden_oracle_cases_match_csharp_rolls()
    {
        foreach (var c in Goldens.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            var inputs = c.GetProperty("inputs");
            int failOracle = c.GetProperty("failRatePermyriad").GetInt32();
            string outcomeOracle = c.GetProperty("outcome").GetString()!;
            int damageOracle = c.GetProperty("damage").GetInt32();

            int target = inputs.GetProperty("targetLevel").GetInt32();
            int attacker = inputs.GetProperty("attackerLevel").GetInt32();
            int ml = inputs.GetProperty("skillMagicLevel").GetInt32();
            int lvlDep = inputs.GetProperty("levelDepend").GetInt32();
            bool wp = inputs.GetProperty("expertiseWeaponPenalty").GetBoolean();
            int mRate = inputs.GetProperty("mCritRatePermille").GetInt32();
            int critRoll = inputs.GetProperty("critRoll").GetInt32();
            int successRoll = inputs.GetProperty("successRoll").GetInt32();
            int secondRoll = inputs.GetProperty("secondSuccessRoll").GetInt32();
            bool casterPlayer = inputs.GetProperty("casterIsPlayer").GetBoolean();

            Assert.Equal(failOracle, ZoneCombat.AcisMagicFailRatePermyriad(target, attacker, ml, lvlDep, wp));

            var req = new ZoneCombat.AcisMagicRollRequest(
                inputs.GetProperty("mAtk").GetDouble(),
                inputs.GetProperty("mDef").GetDouble(),
                inputs.GetProperty("power").GetDouble(),
                attacker,
                target,
                ml,
                lvlDep,
                mRate,
                casterPlayer,
                wp);
            var rng = new AcisMagicRng(critRoll, successRoll, secondRoll);
            var (damage, outcome) = ZoneCombat.RollAcisMagicDamage(rng, req);
            Assert.Equal(ParseOutcome(outcomeOracle), outcome);
            Assert.Equal(damageOracle, damage);
            _ = name;
        }
    }

    static ZoneCombat.MagicOutcome ParseOutcome(string name) => name switch
    {
        "CRITICAL" => ZoneCombat.MagicOutcome.Critical,
        "HALF_FAIL" => ZoneCombat.MagicOutcome.HalfFail,
        "RESISTED" => ZoneCombat.MagicOutcome.Resisted,
        _ => ZoneCombat.MagicOutcome.Normal,
    };

    [Fact]
    public void Acis_mcrit_has_no_mobius_cap()
    {
        var mul = new CombatStatMods();
        mul.Add(new SkillStatFunc(CombatStat.MCritRate, 'm', [50]), 1);
        Assert.Equal(695, ZoneCombat.AcisMcritRatePermille(true, 1.39, mul));
        Assert.Equal(200, ZoneCombat.PlayerMCritRate(true, 1.39, mul));
    }

    [Fact]
    public void Mcrit_rate_permille_matches_calc_m_crit_threshold()
    {
        Assert.True(ZoneCombat.RollAcisMCrit(new Seq(9), 10));
        Assert.False(ZoneCombat.RollAcisMCrit(new Seq(10), 10));
    }

    [Fact]
    public void Magic_fail_uses_ten_thousand_scale_not_mobius_percent()
    {
        int rate = ZoneCombat.AcisMagicFailRatePermyriad(40, 40, 40, 0, false);
        Assert.Equal(100, rate);
        Assert.True(ZoneCombat.RollAcisMagicSuccess(new Seq(101), 40, 40, 40, 0, false));
        Assert.False(ZoneCombat.RollAcisMagicSuccess(new Seq(100), 40, 40, 40, 0, false));
    }

    [Fact]
    public void Level_depend_adds_to_effective_magic_level()
    {
        int withDep = ZoneCombat.AcisMagicFailRatePermyriad(45, 40, 40, 2, false);
        int plain = ZoneCombat.AcisMagicFailRatePermyriad(45, 40, 42, 0, false);
        Assert.Equal(plain, withDep);
    }

    [Fact]
    public void Crit_multiplier_is_four_not_mobius_three()
    {
        var req = BaseRequest();
        var crit = ZoneCombat.RollAcisMagicDamage(new AcisMagicRng(0, 5000), req with { McritRatePermille = 50 });
        Assert.Equal(ZoneCombat.MagicOutcome.Critical, crit.Outcome);
        Assert.Equal((int)(91 * Math.Sqrt(100) / 50 * 20 * 4), crit.Damage);
    }

    [Fact]
    public async Task Failed_magic_still_spends_spiritshot_at_hit_time()
    {
        const int DeathSpike = 1148;
        const int MobId = 9_301_512;
        var rng = new ScriptedCombatRandom(999, 0, 0, 0);
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, ParityMap(), "shot-1512", combatRandom: rng);
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(2508, 5);
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        bag.Equip(bag.Add(99));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(2509, per * 5);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, 2509, true, CancellationToken.None));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        int stackBefore = bag.FindByItemId(2509)!.Count;
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(8);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(bag.FindByItemId(2509)!.Count < stackBefore, "spiritshot inventory consumed on failed hit");
        Assert.True(player.SpiritshotCharge > 0, "auto-recharge after discharge");
    }

    [Fact]
    public async Task Half_fail_magic_emits_attack_failed_sysmsg_and_deals_half_damage_flag()
    {
        const int DeathSpike = 1148;
        const int MobId = 9_301_512;
        // Match pre-hit draw count from Failed_magic_still_spends_spiritshot (shield/cast path), then half-fail branch rolls.
        var rng = new ScriptedCombatRandom(999, 0, 0, 0, 999);
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, ParityMap(), "shot-1512", combatRandom: rng);
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(2508, 5);
        player.CurMp = player.MaxMp = 5000;
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        int hpBefore = mob.CurHp;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(8);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(mob.CurHp < hpBefore);
        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)),
            c => c[1] is SystemMessageMsg m && m.Id == ZoneWorld.SysMsgAttackFailed);
    }

    static SpawnCatalog ParityMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["shot-1512"] = new(
                "shot-1512",
                true,
                [
                    new SpawnNpcDefinition(
                        9_301_512, 90_301, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                        0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                        Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                        Clans: [], Lethalable: true,
                        MDef: 30, MAtk: 10),
                ]),
        });

    sealed class ScriptedCombatRandom : Random
    {
        readonly int[] _values;
        readonly int _fallback;
        int _i;

        public ScriptedCombatRandom(params int[] values) : this(99, values) { }

        public ScriptedCombatRandom(int fallback, params int[] values)
        {
            _fallback = fallback;
            _values = values;
        }

        public override int Next(int maxValue) => maxValue <= 0 ? 0 : Next(0, maxValue);
        public override int Next(int minValue, int maxValue)
        {
            int v = _i < _values.Length ? _values[_i++] : _fallback;
            return Math.Clamp(minValue + v, minValue, maxValue - 1);
        }
    }
}
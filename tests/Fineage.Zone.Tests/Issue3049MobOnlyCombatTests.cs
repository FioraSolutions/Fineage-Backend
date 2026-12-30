using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Fineage#3049 PR A: mob-only combat must not fan out <c>MagicSkillUse</c> with the player as caster
/// (heal/shot mis-attribution regression). Uses npc 21106 as a representative MAGE monster template, not a special case.
/// </summary>
public sealed class Issue3049MobOnlyCombatTests
{
    const int SeerObjectId = 9_211_060;
    const int CursedSeerNpcId = 21106;

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["3049-seer"] = new("3049-seer", true,
            [
                new SpawnNpcDefinition(
                    SeerObjectId,
                    CursedSeerNpcId,
                    "Cursed Seer",
                    NetTestKit.ElfX + 80,
                    NetTestKit.ElfY,
                    NetTestKit.ElfZ,
                    0,
                    Attackable: true,
                    MaxHp: 50_000,
                    RunSpeed: 160f,
                    WalkSpeed: 90f,
                    RespawnDelaySeconds: 60,
                    RespawnRandomSeconds: 0,
                    NpcType: "Monster",
                    Level: 34,
                    AttackSpeed: 253,
                    Aggressive: true,
                    AggroRange: 500,
                    ClanHelpRange: 300,
                    Clans: ["monster_eye_clan"],
                    Lethalable: true)
            ])
        });

    [Fact]
    public async Task Mob_only_combat_has_no_player_caster_MagicSkillUse()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, Map(), "3049-seer", combatRandom: new Always(0));
        var rec = kit.Record();
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        player.MaxHp = 50_000;
        player.CurHp = 50_000;
        player.AutoShots.Clear();

        Assert.Null(await kit.World.TrySelectTargetAsync(session, SeerObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, SeerObjectId, CancellationToken.None));

        long end = kit.Now.ToUnixTimeMilliseconds() + 45_000;
        while (kit.Now.ToUnixTimeMilliseconds() < end)
        {
            kit.Now = kit.Now.AddMilliseconds(ZoneCombat.AttackTimeMs(253));
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds());
            await kit.World.RunCombatTickAsync(CancellationToken.None);
        }

        var playerCaster = rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
            .Select(a => (MagicSkillUseMsg)a[1]!)
            .Where(m => m.CasterObjectId == player.ObjectId)
            .ToList();
        Assert.Empty(playerCaster);
    }

    sealed class Always(int value) : Random
    {
        public override int Next(int maxValue) => Math.Clamp(value, 0, Math.Max(0, maxValue - 1));
        public override int Next(int minValue, int maxValue) => Math.Clamp(value, minValue, maxValue - 1);
    }
}
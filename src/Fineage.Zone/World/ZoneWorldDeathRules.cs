using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius death consequences for a player: exp loss from the level's exp bar
/// (<c>Player.calculateDeathExpPenalty</c>, <c>Player.java:5318-5363</c>), the Death Penalty roll and skill 5076
/// (<c>Player.calculateDeathPenaltyBuffLevel</c> / <c>increaseDeathPenaltyBuffLevel</c>, <c>:11690-11743</c>), and the
/// delevel that <c>PlayerStat.removeExp</c> may cause (<c>PlayableStat.java:94-122</c>).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>SystemMessageId 1916 YOUR_DEATH_PENALTY_IS_NOW_LEVEL_S1</c>.</summary>
    internal const int DeathPenaltyMessageId = 1916;

    /// <summary>
    /// Mobius <c>Player.deathPenalty(...)</c> (<c>:4889-4931</c>): a death that came from a monster costs exp off the
    /// current level's bar, then rolls the Death Penalty buff. Both are skipped when nothing killed the character
    /// (admin kill, scripted death), exactly like Mobius, which warns and returns on a null killer.
    /// </summary>
    void ApplyDeathConsequences(ZoneEntity player, int killerObjectId, bool noblesseBlessing = false)
    {
        if (player.Session == null || killerObjectId <= 0)
            return;
        if (!_byId.TryGetValue(killerObjectId, out var killer))
            return;

        // Mobius Player.isLucky(): level <= 9 and carrying skill 194 "Lucky" ("Prevents the Death Penalty while you
        // are Level 9 or lower"). doDie skips calculateDeathExpPenalty for a lucky character and
        // calculateDeathPenaltyBuffLevel returns before the roll, so a newbie loses neither exp nor gets a penalty.
        if (IsLucky(player))
        {
            ZoneLog.Info($"[death] lucky object={player.ObjectId} level={player.Level}: no exp loss, no death penalty");
            return;
        }

        // Mobius CT_0 Player.doDie: exp is lost on any death (PvE, PvP and PK) unless the victim stands in a
        // non-siege PVP zone (arena). calculateDeathPenaltyBuffLevel skips PVP / siege zones and, for a playable
        // killer, only rolls when the victim carries karma.
        // NoblesseBless zeroes the exp loss and the Death Penalty roll. ApplyPlayerDeath already stopped the
        // abnormal with the rest of the effect list and passed that fact in.
        if (noblesseBlessing)
            ZoneLog.Info($"[death] noblesse blessing consumed object={player.ObjectId}");

        if (killer.Kind == ZoneEntityKind.Player)
        {
            if (InArenaOnly(player))
                return;
            if (noblesseBlessing)
                return;
            ApplyDeathExpLoss(player, killer);
            if (player.Karma > 0 && !InPvpArea(player))
                RollDeathPenalty(player, killer);
            return;
        }

        if (noblesseBlessing)
            return;
        ApplyDeathExpLoss(player, killer);
        RollDeathPenalty(player, killer);
    }

    /// <summary>Mobius <c>CommonSkill.LUCKY</c> (194): the newbie passive every class tree auto-grants at level 1.</summary>
    internal const int LuckySkillId = 194;

    /// <summary>Mobius <c>Player.isLucky()</c>: <c>getLevel() &lt;= 9 &amp;&amp; isAffectedBySkill(LUCKY)</c>.</summary>
    internal static bool IsLucky(ZoneEntity player) =>
        player.Level <= 9 && player.KnownSkills.ContainsKey(LuckySkillId);

    /// <summary>
    /// Mobius <c>Player.calculateDeathExpPenalty</c>: the bar of the level the character is on is what the share is
    /// taken from, so the loss follows the level table and not the absolute exp. The exp never goes below the start
    /// of the level, and <c>PlayableStat.removeExp</c> delevels when the bar underflows.
    /// </summary>
    void ApplyDeathExpLoss(ZoneEntity player, ZoneEntity? killer = null)
    {
        if (player.Session == null)
            return;
        double percent = _deathRules.PercentForLevel(player.Level);
        if (percent <= 0d)
            return;

        var table = _game.Classes?.Experience;
        if (table == null)
            return;

        long levelBarStart = ExpToBeLevel(table, player.Level);
        long levelBarEnd = ExpToBeLevel(table, player.Level + 1);
        if (levelBarEnd <= levelBarStart)
            return;

        long lost = _deathRules.ExpLost(player.Level, levelBarEnd - levelBarStart);
        if (killer != null)
            lost = (long)Math.Round(lost * ClanWarDeathExpShare(player, killer));
        if (lost <= 0)
            return;

        // PlayableStat.removeExp: exp never goes negative, and when it falls under the level's own floor the level
        // follows it down (Delevel, the reference default) instead of the bar being clipped.
        // Mobius setExpBeforeDeath(getExp()) before removeExp — resurrection restore uses this snapshot.
        long before = player.Exp;
        player.ExpBeforeDeath = before;
        player.Exp = Math.Max(0, before - lost);

        int level = player.Level;
        if (player.Exp < levelBarStart && player.Level > 1)
            level = LevelForExp(table, player.Exp);
        bool deleveled = level < player.Level;
        int delevelAmount = player.Level - level;
        player.Level = level;

        // Mobius Delevel = true: the bar is re-synced to the level the exp fell into, then addLevel runs for the
        // difference. A delevel never refills HP/MP (only a level *gain* does), so the maxima move but the bars stay.
        if (deleveled && _game.Classes != null && _game.Classes.TryGet(player.ClassId, out var template) && template != null)
        {
            // Shared maxima path: class table + equipped bonuses + stat mods, clamping current down.
            RefreshPlayerMaxima(player, fanout: false);
            DecreaseSkillsOnDelevel(player);
            RefreshKnownSkills(player);
            RefreshGradePenalty(player);
            RefreshWeightPenalty(player);
        }

        ZoneLog.Info(
            $"[death] exp object={player.ObjectId} level={player.Level} lost={lost} ({before}->{player.Exp})" +
            (deleveled ? $" delevel={delevelAmount}" : ""));

        if (player.Session is { } session)
            SendExpStatus(session, player, deleveled);
    }

    /// <summary>
    /// Mobius <c>Player.calculateDeathPenaltyBuffLevel</c> (<c>:11690-11720</c>): a <c>DeathPenaltyChance</c> roll from
    /// a monster death adds one Death Penalty level, and <c>increaseDeathPenaltyBuffLevel</c> then applies skill 5076,
    /// sends <c>EtcStatusUpdate</c> and message 1916.
    /// </summary>
    void RollDeathPenalty(ZoneEntity player, ZoneEntity killer)
    {
        if (player.DeathPenaltyLevel >= DeathPenalty.MaxLevel)
            return;
        int chance = _deathRules.DeathPenaltyChance;
        if (chance <= 0)
            return;

        // Mobius Rnd.get(1, 100) <= chance: an inclusive 1..chance roll out of 100.
        int roll = Rng(_deathRandom, player).Next(1, 101);
        if (roll > chance)
            return;

        player.DeathPenaltyLevel = Math.Min(player.DeathPenaltyLevel + 1, DeathPenalty.MaxLevel);
        // The passive fold is not in KnownSkills, so the level alone changes the stats: recompute the live speed and
        // hand the owner the new sheet, then tell them the level went up. Skill 5076 folds pAtkSpd/mAtkSpd, so the
        // knownlist gets the new pair on the same single stat-broadcast path (#1230).
        RefreshRunSpeedAndFanout(player);
        FanoutNetEtcStatus(player);
        MarkStatsDirty(player);

        int level = player.DeathPenaltyLevel;
        ZoneLog.Info($"[death] penalty object={player.ObjectId} npc={killer.NpcId} roll={roll}/{chance} level={level}");

        if (player.Session is not { } session)
            return;
        NetBridge?.FanoutSystemMessage([player.ObjectId], new SystemMessageMsg
        {
            Id = DeathPenaltyMessageId,
            Text = $"Your Death Penalty is now level {level}.",
            Params = [level.ToString(System.Globalization.CultureInfo.InvariantCulture)]
        });
        // The level is durable: Mobius writes characters.death_penalty_level with the rest of the row on save.
        _persist.SaveDeathPenalty(session.Account, session.ObjectId, level);
    }

    /// <summary>
    /// Mobius <c>Player.restoreExp</c>: return <c>(expBeforeDeath - exp) * restorePercent / 100</c>, then clear the
    /// snapshot. Power 0 restores nothing (village revive / empty Resurrection power).
    /// </summary>
    void RestoreExpFromDeath(ZoneEntity player, double restorePercent)
    {
        if (player.Session == null || player.ExpBeforeDeath <= 0 || restorePercent <= 0d)
        {
            player.ExpBeforeDeath = 0;
            return;
        }

        long lost = Math.Max(0, player.ExpBeforeDeath - player.Exp);
        long gained = (long)Math.Round(lost * restorePercent / 100d);
        player.ExpBeforeDeath = 0;
        if (gained <= 0)
            return;

        bool leveled = ApplyExpSp(player, gained, sp: 0);
        ZoneLog.Info(
            $"[death] restore object={player.ObjectId} gained={gained} percent={restorePercent:F1} exp={player.Exp}");
        SendExpStatus(player.Session, player, deleveled: false);
        if (leveled)
            SelfUserInfo(player);
    }

    /// <summary>
    /// Mobius <c>Formulas.calculateSkillResurrectRestorePercent</c>: WIT bonus lifts the skill power, capped at 90
    /// (except exact 0 / 100 passthrough).
    /// </summary>
    double SkillResurrectRestorePercent(ZoneEntity caster, int skillPower)
    {
        double baseRestore = skillPower;
        if (baseRestore is 0d or 100d)
            return baseRestore;

        double witBonus = EffectiveAttributes(caster).WitBonus;
        double restore = baseRestore * witBonus;
        if ((restore - baseRestore) > 20.0)
            restore += 20.0;
        restore = Math.Max(restore, baseRestore);
        return Math.Min(restore, 90.0);
    }

    /// <summary>
    /// Exp / level sheet after a death loss. Mobius sends <c>UserInfo</c> from <c>PlayerStat.addLevel</c>; the
    /// StatusUpdate is what the client's exp bar actually redraws from, so both go out.
    /// </summary>
    void SendExpStatus(ZoneSession session, ZoneEntity player, bool deleveled)
    {
        var status = new StatusUpdateMsg
        {
            ObjectId = player.ObjectId,
            AttributeIds =
            [
                InterludeStatus.Level,
                InterludeStatus.Exp,
                InterludeStatus.MaxHp,
                InterludeStatus.MaxMp
            ],
            Values =
            [
                player.Level,
                (int)Math.Min(int.MaxValue, player.Exp),
                player.MaxHp,
                player.MaxMp
            ]
        };
        SelfUserInfo(player);
        if (NetBridge == null)
            return;
        int[] self = [player.ObjectId];
        NetBridge.FanoutStatusUpdate(self, status);
        var vitals = BuildUserInfoVitals(player);
        NetBridge.FanoutPlayerStats(self, new Fineage.Protocol.PlayerStatsMsg
        {
            ObjectId = player.ObjectId,
            Level = player.Level,
            Exp = player.Exp,
            Sp = player.Sp,
            Hp = player.CurHp,
            MaxHp = player.MaxHp,
            Mp = player.CurMp,
            MaxMp = player.MaxMp,
            Cp = vitals.CurCp,
            MaxCp = vitals.MaxCp
        });
        if (deleveled)
            NetBridge.FanoutSkillList(self,
                Fineage.Zone.Net.NetEnterWorldProjector.BuildSkills(player, NowUnixMs()));
    }

    /// <summary>
    /// Mobius <c>Player.checkPlayerSkills</c> (<c>:12602-12640</c>) under <c>DecreaseSkillOnDelevel</c>: a trainer
    /// skill whose row is now more than nine levels above the character (Expertise is exempt) drops to the highest
    /// row still in range, or leaves the book when there is none. Auto-get rows are re-derived from the level by
    /// <see cref="RefreshKnownSkills"/>, so only the learned list is touched here.
    /// </summary>
    void DecreaseSkillsOnDelevel(ZoneEntity player)
    {
        if (player.LearnedSkills.Count == 0 || _game.Classes == null)
            return;

        IReadOnlyList<int> chain = _game.Classes.TryGet(player.ClassId, out _)
            ? _game.Classes.ParentChain(player.ClassId)
            : [player.ClassId];
        var trees = new List<ClassSkillTree>(chain.Count);
        foreach (int chainClassId in chain)
        {
            var tree = _game.SkillTrees.FindClass(chainClassId);
            if (tree != null)
                trees.Add(tree);
        }
        if (trees.Count == 0)
            return;

        foreach (var (skillId, learnedLevel) in player.LearnedSkills.ToList())
        {
            // Mobius looks the learned level up in the class tree; a skill that is not in the tree keeps its level.
            bool inTree = trees.Any(t => t.Skills.Any(e => e.SkillId == skillId && e.Level == learnedLevel));
            if (!inTree)
                continue;

            int levelDiff = skillId == Expertise.SkillId ? 0 : 9;
            var row = trees
                .SelectMany(t => t.Skills)
                .FirstOrDefault(e => e.SkillId == skillId && e.Level == learnedLevel);
            if (row.SkillId == 0 || player.Level >= row.GetLevel - levelDiff)
                continue;

            int next = -1;
            foreach (var e in trees.SelectMany(t => t.Skills))
            {
                if (e.SkillId != skillId || e.Level <= next)
                    continue;
                if (player.Level >= e.GetLevel - levelDiff)
                    next = e.Level;
            }

            if (next <= 0)
                player.LearnedSkills.Remove(skillId);
            else
                player.LearnedSkills[skillId] = next;
        }
    }

    /// <summary>Mobius <c>ExperienceData.getExpForLevel</c>; levels outside the table clamp to its ends.</summary>
    static long ExpToBeLevel(ExperienceTable table, int level)
    {
        if (level <= 1)
            return 0;
        int highest = Math.Min(table.MaxLevel, table.HighestRow);
        if (level > highest)
            level = highest;
        return table.ExpToBeLevel(level);
    }

    /// <summary>Highest level whose cumulative exp is still &lt;= <paramref name="exp"/> (Mobius <c>removeExp</c>).</summary>
    static int LevelForExp(ExperienceTable table, long exp)
    {
        int highest = Math.Min(table.MaxLevel, table.HighestRow);
        int level = 1;
        for (int candidate = 2; candidate <= highest; candidate++)
        {
            if (exp < table.ExpToBeLevel(candidate))
                break;
            level = candidate;
        }
        return level;
    }
}

using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// aCis death consequences for a player: exp loss from the level's exp bar
/// (<c>L2PcInstance.deathPenalty</c>), the Death Penalty roll and skill 5076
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
        if (PlayerDeathConsequenceRules.IsLucky(player.Level, player.KnownSkills.ContainsKey(PlayerDeathConsequenceRules.LuckySkillId)))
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

    /// <summary>
    /// Mobius <c>Player.calculateDeathExpPenalty</c>: the bar of the level the character is on is what the share is
    /// taken from, so the loss follows the level table and not the absolute exp. The exp never goes below the start
    /// of the level, and <c>PlayableStat.removeExp</c> delevels when the bar underflows.
    /// </summary>
    void ApplyDeathExpLoss(ZoneEntity player, ZoneEntity? killer = null)
    {
        if (player.Session == null)
            return;

        var table = _game.Classes?.Experience;
        if (table == null)
            return;

        var context = BuildDeathExpLossContext(player, killer);
        var computation = PlayerDeathConsequenceRules.ComputeDeathExpLoss(
            player.Exp, player.Level, _deathRules, table, context);
        if (computation.Lost <= 0)
            return;

        // aCis calculateDeathExpPenalty: updateKarmaLoss(lostExp) before removeExp.
        ApplyKarmaLossFromDeathPenalty(player, computation.Lost);

        // PlayableStat.removeExp: exp never goes negative, and when it falls under the level's own floor the level
        // follows it down (Delevel, the reference default) instead of the bar being clipped.
        // Mobius setExpBeforeDeath(getExp()) before removeExp — resurrection restore uses this snapshot.
        player.ExpBeforeDeath = computation.ExpBeforeDeath;
        player.Exp = computation.NewExp;

        bool deleveled = computation.Deleveled;
        int delevelAmount = computation.DelevelAmount;
        player.Level = computation.NewLevel;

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
            $"[death] exp object={player.ObjectId} level={player.Level} lost={computation.Lost} ({computation.ExpBeforeDeath}->{player.Exp})" +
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
        int next = PlayerDeathConsequenceRules.DeathPenaltyLevelAfterRoll(player.DeathPenaltyLevel, chance, roll);
        if (next == player.DeathPenaltyLevel)
            return;

        player.DeathPenaltyLevel = next;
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
        _persist.SaveDeathPenalty(session, level);
    }

    /// <summary>
    /// Mobius <c>Player.restoreExp</c>: return <c>(expBeforeDeath - exp) * restorePercent / 100</c>, then clear the
    /// snapshot. Power 0 restores nothing (village revive / empty Resurrection power).
    /// </summary>
    /// <returns>True when a <c>UserInfo</c> was sent for karma or level change.</returns>
    bool RestoreExpFromDeath(ZoneEntity player, double restorePercent)
    {
        if (player.Session == null)
        {
            player.ExpBeforeDeath = 0;
            return false;
        }

        long gained = PlayerDeathConsequenceRules.ComputeResurrectionExpGain(
            player.ExpBeforeDeath, player.Exp, restorePercent);
        player.ExpBeforeDeath = 0;
        if (gained <= 0)
            return false;

        int karmaBefore = player.Karma;
        int levelBefore = player.Level;
        ApplyExpSp(player, gained, sp: 0);
        bool karmaChanged = player.Karma != karmaBefore;
        bool leveled = player.Level != levelBefore;
        ZoneLog.Info(
            $"[death] restore object={player.ObjectId} gained={gained} percent={restorePercent:F1} exp={player.Exp}");
        SendExpStatus(player.Session, player, deleveled: false, fanoutUserInfo: false);
        bool sentUserInfo = false;
        if (karmaChanged || leveled)
        {
            SelfUserInfo(player);
            sentUserInfo = true;
        }

        if (karmaBefore > 0 && player.Karma == 0)
            FanoutCharInfoPeers(player);
        return sentUserInfo;
    }

    /// <summary>
    /// Mobius <c>Formulas.calculateSkillResurrectRestorePercent</c>: WIT bonus lifts the skill power, capped at 90
    /// (except exact 0 / 100 passthrough).
    /// </summary>
    double SkillResurrectRestorePercent(ZoneEntity caster, int skillPower) =>
        PlayerDeathConsequenceRules.SkillResurrectRestorePercent(skillPower, EffectiveAttributes(caster).WitBonus);

    /// <summary>
    /// Exp / level sheet after a death loss. Mobius sends <c>UserInfo</c> from <c>PlayerStat.addLevel</c>; the
    /// StatusUpdate is what the client's exp bar actually redraws from, so both go out.
    /// </summary>
    void SendExpStatus(ZoneSession session, ZoneEntity player, bool deleveled, bool fanoutUserInfo = true)
    {
        var status = new StatusUpdateMsg
        {
            ObjectId = player.ObjectId,
            WireGeneration = RequireWireGeneration(player),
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
        if (fanoutUserInfo)
            SelfUserInfo(player);
        if (NetBridge == null)
            return;
        int[] self = [player.ObjectId];
        NetBridge.FanoutStatusUpdate(self, status);
        var vitals = BuildUserInfoVitals(player);
        NetBridge.FanoutPlayerStats(self, new Fineage.Protocol.PlayerStatsMsg
        {
            ObjectId = player.ObjectId,
            WireGeneration = RequireWireGeneration(player),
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
    /// skill whose row is now more than nine levels above the character (Expertise without the +9 margin) drops to the highest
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

        PlayerDeathConsequenceRules.ApplyDelevelSkillAdjustments(player.LearnedSkills, player.Level, trees);
    }

    DeathExpLossContext BuildDeathExpLossContext(ZoneEntity player, ZoneEntity? killer)
    {
        bool inPvp = InPvpArea(player);
        bool inSiege = InActiveSiegePvp(player.X, player.Y, player.Z);
        bool killerPlayer = killer?.Kind == ZoneEntityKind.Player;
        bool killerSiegeGuard = killer?.SiegeNpc?.Role == SiegeNpcRole.Guard;
        return new DeathExpLossContext(
            InPvpZone: inPvp,
            InsideSiegeZone: inSiege,
            VictimSiegeParticipant: PlayerSiegeState(player) != 0,
            FestivalParticipant: PlayerInFestivalArena(player.ObjectId),
            ClanWarEitherSide: killerPlayer && killer != null && ClansAtWarEitherSide(player, killer),
            KillerIsPlayer: killerPlayer,
            KillerIsSiegeGuard: killerSiegeGuard,
            VictimKarma: player.Karma,
            KarmaExpLostRate: AcisDeathExpDefaults.RateKarmaExpLost);
    }
}

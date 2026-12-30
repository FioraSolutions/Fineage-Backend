using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Quests;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Rewards;
using Fineage.Zone.Party;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    void GrantKillReward(ZoneEntity killer, ZoneEntity npc, PartyMembershipCatalog catalog)
    {
        if (killer.Kind != ZoneEntityKind.Player || killer.Session == null || npc.Kind != ZoneEntityKind.Npc)
            return;
        ApplyQuestKill(killer, npc, catalog);
        LevelSoulCrystals(killer, npc);
        DistributeKillReward(npc, catalog);
    }

    /// <summary>
    /// Mobius <c>Attackable.calculateRewards</c>: exp/SP come from the monster template and are shared by the damage
    /// share (not paid to the last hit). Zero outside <c>MonsterExpMaxLevelDifference</c>.
    /// </summary>
    void DistributeKillReward(ZoneEntity npc, PartyMembershipCatalog catalog)
    {
        if (IsTreasureBox(npc.NpcId))
            return;
        long rewardExp = npc.RewardExp;
        int rewardSp = npc.RewardSp;
        if (rewardExp <= 0 && rewardSp <= 0)
            return;

        // aCis calculateRewards: damage above 1 counts; attacker must be within PartyRange (3D + collision) of corpse.
        var damage = new Dictionary<int, long>();
        long totalDamage = 0;
        foreach (var (id, dealt) in npc.DamageBy)
        {
            if (dealt <= 1 || !_byId.TryGetValue(id, out var attacker) || attacker.Kind != ZoneEntityKind.Player ||
                attacker.Session == null || attacker.Dead)
                continue;
            if (!InPartyKillRangeFromCorpse(npc, attacker))
                continue;
            damage[id] = dealt;
            totalDamage += dealt;
        }

        if (totalDamage <= 0)
            return;

        int maxLevelDifference = ZoneRewardSettings.MonsterExpMaxLevelDifference;
        var settled = new HashSet<int>();
        foreach (var (id, dealt) in damage)
        {
            if (settled.Contains(id) || !_byId.TryGetValue(id, out var attacker) || attacker.Session == null)
                continue;

            if (catalog.TryGetRoster(id, out var roster))
            {
                SharePartyKill(roster, npc, damage, totalDamage, rewardExp, rewardSp, maxLevelDifference, settled, catalog);
                continue;
            }

            if (_party.InParty(id))
            {
                ZoneLog.Warn(
                    $"party_kill_reward_solo_while_in_party attacker={id} npc={npc.NpcId} npcObj={npc.ObjectId} " +
                    $"catalogGen={catalog.Generation} damage={dealt} cause=missing_or_stale_membership_snapshot");
            }

            settled.Add(id);
            var share = KillRewardFormula.CalculateExpAndSp(
                attacker.Level, npc.Level, rewardExp, rewardSp, dealt, totalDamage, maxLevelDifference);
            double penalizedExp = share.Exp * ServitorExpMultiplier(attacker);
            double rawExp = penalizedExp;
            if (TryOverhitBonus(npc, attacker, penalizedExp, out long overhitBonus))
            {
                rawExp += overhitBonus;
                FanoutOverHitNotice(attacker.Session);
            }

            SendKillReward(
                attacker.Session,
                attacker,
                rawExp * _rates.RateXp,
                share.Sp * _rates.RateSp);
        }

        ClearOverhit(npc);
    }

    /// <summary>
    /// Mobius <c>Party.distributeXpAndSp</c> / aCis over the members of one party that took part in the kill.
    /// Vitality points and <c>useVitalityRate</c> from Mobius are not ported (Interlude Fineage has no vitality system).
    /// </summary>
    void SharePartyKill(
        PartyKillRoster roster,
        ZoneEntity npc,
        Dictionary<int, long> damage,
        long totalDamage,
        long rewardExp,
        int rewardSp,
        int maxLevelDifference,
        HashSet<int> settled,
        PartyMembershipCatalog catalog)
    {
        var members = new List<ZoneEntity>(roster.MemberIds.Length);
        long partyDamage = 0;
        int partyLevel = 0;
        int inRangeCount = 0;
        int outOfRangeCount = 0;
        foreach (int memberId in roster.MemberIds)
        {
            if (!_byId.TryGetValue(memberId, out var member) || member.Kind != ZoneEntityKind.Player ||
                member.Session == null || member.Dead)
                continue;
            if (!InPartyKillRangeFromCorpse(npc, member))
            {
                outOfRangeCount++;
                continue;
            }

            inRangeCount++;
            members.Add(member);
            settled.Add(memberId);
            partyDamage += damage.GetValueOrDefault(memberId);
            partyLevel = Math.Max(partyLevel, member.Level);
        }

        if (members.Count == 0)
        {
            ZoneLog.Info(
                $"party_kill_reward_none_in_range party={roster.PartyId} npc={npc.NpcId} catalogGen={catalog.Generation} " +
                $"mates_out_of_range={outOfRangeCount}");
            return;
        }

        if (partyDamage <= 0)
        {
            ZoneLog.Info(
                $"party_kill_reward_no_damage_in_party party={roster.PartyId} npc={npc.NpcId} catalogGen={catalog.Generation} " +
                $"in_range={inRangeCount}");
            return;
        }

        // Mobius PartyXpCutoffMethod = level: members more than PartyXpCutoffLevel below the top level earn nothing.
        var valid = members.Where(m => partyLevel - m.Level <= KillRewardFormula.PartyXpCutoffLevel).ToList();
        if (valid.Count == 0)
            return;

        double partyMul = partyDamage < totalDamage ? (double)partyDamage / totalDamage : 1;
        var pool = KillRewardFormula.CalculateExpAndSp(
            partyLevel, npc.Level, rewardExp, rewardSp, partyDamage, totalDamage, maxLevelDifference);
        double bonus = KillRewardFormula.PartyBonus(valid.Count);
        double pooledExp = pool.Exp * partyMul * bonus;
        foreach (var member in valid)
        {
            if (!TryOverhitBonus(npc, member, pooledExp, out long overhitBonus) || overhitBonus <= 0)
                continue;
            pooledExp += overhitBonus;
            FanoutOverHitNotice(member.Session);
            break;
        }

        double expPool = pooledExp * _rates.RateXp;
        double spPool = pool.Sp * partyMul * bonus * _rates.RateSp;

        long sqLevelSum = 0;
        foreach (var member in valid)
            sqLevelSum += (long)member.Level * member.Level;
        if (sqLevelSum <= 0)
            return;

        foreach (var member in valid)
        {
            double share = (double)((long)member.Level * member.Level) / sqLevelSum;
            // Mobius Party.distributeXpAndSp: the servitor penalty scales the member's exp share.
            SendKillReward(member.Session!, member, expPool * share * ServitorExpMultiplier(member), spPool * share);
        }
    }

    /// <summary>
    /// Pays one player's share: exp/SP into the counter, SystemMessage 95, StatusUpdate and UserInfo, save, then the
    /// level-up packets when the exp crossed a row.
    /// </summary>
    void SendKillReward(ZoneSession session, ZoneEntity player, double rawExp, double rawSp)
    {
        (rawExp, rawSp) = SharePetExp(player, rawExp, rawSp);
        long exp = KillRewardFormula.Round(rawExp);
        int sp = (int)Math.Min(int.MaxValue, KillRewardFormula.Round(rawSp));
        if (exp <= 0 && sp <= 0)
            return;

        bool levelled = ApplyExpSpAndNotifyPlayer(player, exp, sp);
        var notice = new SystemMessageMsg
        {
            Id = KillRewardMessageId,
            Params = [exp.ToString(System.Globalization.CultureInfo.InvariantCulture), sp.ToString(System.Globalization.CultureInfo.InvariantCulture)],
            Text = $"You have earned {exp} experience and {sp} SP."
        };
        // StatusUpdate carries live Exp/Sp/Level; UserInfo refreshes the full sheet (vitals + template stats).
        var status = new StatusUpdateMsg
        {
            ObjectId = player.ObjectId,
            WireGeneration = RequireWireGeneration(player),
            AttributeIds =
            [
                InterludeStatus.Level,
                InterludeStatus.Exp,
                InterludeStatus.Sp,
                InterludeStatus.CurHp,
                InterludeStatus.MaxHp,
                InterludeStatus.CurMp,
                InterludeStatus.MaxMp
            ],
            Values =
            [
                player.Level,
                (int)Math.Min(int.MaxValue, player.Exp),
                player.Sp,
                player.CurHp,
                player.MaxHp,
                player.CurMp,
                player.MaxMp
            ]
        };
        if (NetBridge != null)
        {
            int[] self = [player.ObjectId];
            var vitals = BuildUserInfoVitals(player);
            NetBridge.FanoutSystemMessage(self, new SystemMessageMsg
            {
                Id = notice.Id,
                Text = notice.Text,
                Params = notice.Params ?? []
            });
            NetBridge.FanoutStatusUpdate(self, status);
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
        }

        SaveQuestProgress(session, player);

        // Mobius addExpAndSp → addLevel: level up after the exp notice so the client sees "earned exp", then level up.
        if (levelled)
            ApplyLevelUp(session, player);
    }

    internal const int KillRewardMessageId = 95;

    void SaveQuestProgress(ZoneSession session, ZoneEntity entity) =>
        _persist.SaveQuestProgress(session, entity);

    bool TryPlayer(ZoneSession session, out ZoneEntity player)
    {
        if (_byId.TryGetValue(session.ObjectId, out player!) &&
            player.Kind == ZoneEntityKind.Player &&
            player.Inventory != null)
            return true;
        player = null!;
        return false;
    }

    /// <summary>Reads the catalog once at reward time (callers that already captured a snapshot should use the overload).</summary>
    void GrantKillReward(ZoneEntity killer, ZoneEntity npc) =>
        GrantKillReward(killer, npc, _party.MembershipCatalog);

    /// <summary>
    /// Mobius <c>Npc.canInteract</c>: <c>isInsideRadius3D(player, INTERACTION_DISTANCE)</c> — the talk gate, and the gate
    /// <c>Npc.onBypassFeedback</c> / <c>Util.isInsideRangeOfObjectId</c> (chained after <c>validateHtmlAction</c>) apply to
    /// bypass commands. Retail <c>RequestBuyItem</c> / <c>MultiSellChoose</c> / private stores use the same sphere.
    /// </summary>
    bool InTalkRange(ZoneEntity player, ZoneEntity npc) =>
        NpcHtmlProtocol.InRange(player.X, player.Y, player.Z, npc.X, npc.Y, npc.Z, _game.Quests.TalkRange);

    /// <summary>
    /// Mobius item-gate distance: <c>isInsideRadius2D(target, Npc.INTERACTION_DISTANCE)</c>. Retail uses the flat circle for
    /// <c>SendWareHouseDepositList</c> / <c>SendWareHouseWithDrawList</c> / <c>RequestPackageSend</c>,
    /// <c>isInsideRadius2D(trainer, …)</c> for skill acquisition and <c>isInsideRadius2D</c> for quest events
    /// (<c>Player.processQuestEvent</c>). Only <c>Npc.canInteract</c> and the buy/multisell/private-store packets are 3D.
    /// </summary>
    bool InInteractCircle(ZoneEntity player, ZoneEntity npc) =>
        ZoneCombat.Within(player.X, player.Y, npc.X, npc.Y, _game.Quests.TalkRange);

    /// <summary>The distance check an NPC interaction packet sits behind, taken from the Mobius packet it mirrors.</summary>
    internal enum InteractGate
    {
        /// <summary><c>isInsideRadius3D(…, Npc.INTERACTION_DISTANCE)</c>: talk, buy/sell/multisell, teleport, buffs.</summary>
        Sphere3D,
        /// <summary><c>isInsideRadius2D(…, Npc.INTERACTION_DISTANCE)</c>: bypass links, warehouse lists, freight send, skill learn, quest events.</summary>
        Circle2D
    }

    bool InInteractGate(ZoneEntity player, ZoneEntity npc, InteractGate gate) =>
        gate == InteractGate.Circle2D ? InInteractCircle(player, npc) : InTalkRange(player, npc);

    /// <summary>
    /// Where the talk walk stops: Mobius <c>moveToPawn(object, 60)</c> with both collision radii
    /// (<c>CreatureAI.maybeMoveToPawn</c>), so a ledge or a platform NPC is walked up to instead of aimed at from
    /// 230 XY units away — a 3D gate would then refuse the arrival as "range".
    /// </summary>
    int InteractReach(ZoneEntity player, ZoneEntity npc) =>
        ZoneCombat.Reach(ZoneCombat.InteractOffset, CollisionRadiusOf(player), CollisionRadiusOf(npc));

    static bool EventOk(string text)
    {
        foreach (char c in text)
        {
            if (c is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-'))
                return false;
        }

        return true;
    }

    static string FailureCode(QuestFailure failure) => failure switch
    {
        QuestFailure.Unknown => QuestProtocol.Unknown,
        QuestFailure.Limit => QuestProtocol.Limit,
        QuestFailure.State => QuestProtocol.State,
        QuestFailure.Abort => QuestProtocol.Abort,
        QuestFailure.Item => QuestProtocol.Item,
        QuestFailure.BadRequest => "bad_request",
        _ => "bad_request"
    };
}
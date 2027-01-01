using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Net.Contract;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Rewards;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Mobius SystemMessageId 96 <c>YOUR_LEVEL_HAS_INCREASED</c>.</summary>
    internal const int LevelUpMessageId = 96;

    /// <summary>
    /// Mobius <c>PlayerStat.addLevel</c>: <c>rewardSkills()</c> (auto-learn the rows the new level unlocked, AutoLearnSkills
    /// is on in Interlude), <c>broadcastPacket(SocialAction.LEVEL_UP)</c>, <c>YOUR_LEVEL_HAS_INCREASED</c>,
    /// <c>refreshOverloaded()</c> + <c>refreshExpertisePenalty()</c>, then a LEVEL/MAX_CP/MAX_HP/MAX_MP StatusUpdate and a
    /// full UserInfo. The new SkillList is what puts the freshly learned skill on the client skill window — without it the
    /// character levels up and still has the old book.
    /// </summary>
    void ApplyLevelUp(ZoneSession session, ZoneEntity player)
    {
        // Mobius PlayerStat.addLevel: the tutorial hears CE40 first, once per addLevel call.
        NotifyTutorial(player, TutorialScript.LevelUp);
        // rewardSkills: rebuild the book from the tree at the new level. RefreshRunSpeed inside also folds any
        // passive mastery the new rows brought (Quick Step / Agile Movement), so the live speed is correct.
        RefreshKnownSkills(player);
        RefreshGradePenalty(player);      // refreshExpertisePenalty
        RefreshWeightPenalty(player);     // refreshOverloaded (max load grew with the level)

        // Mobius broadcastPacket(new SocialAction(this, LEVEL_UP)): the gesture goes to self and every peer in view.
        // Not the panel gesture path: level-up is never gated by canMakeSocialAction.
        BroadcastSocial(player, SocialActionId.LevelUp);

        var status = new StatusUpdateMsg
        {
            ObjectId = player.ObjectId,
            WireGeneration = RequireWireGeneration(player),
            AttributeIds =
            [
                InterludeStatus.Level,
                InterludeStatus.MaxCp,
                InterludeStatus.MaxHp,
                InterludeStatus.MaxMp
            ],
            Values =
            [
                player.Level,
                BuildUserInfoVitals(player).MaxCp,
                player.MaxHp,
                player.MaxMp
            ]
        };
        SelfUserInfo(player);

        if (NetBridge != null)
        {
            int[] self = [player.ObjectId];
            NetBridge.FanoutSystemMessage(self, new SystemMessageMsg
            {
                Id = LevelUpMessageId,
                Text = "Your level has increased!",
                Params = []
            });
            NetBridge.FanoutStatusUpdate(self, status);
            NetBridge.FanoutSkillList(self,
                Fineage.Zone.Net.NetEnterWorldProjector.BuildSkills(player, NowUnixMs()));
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
                Cp = BuildUserInfoVitals(player).CurCp,
                MaxCp = BuildUserInfoVitals(player).MaxCp
            });
        }
    }

    void QueueList(ZoneSession session)
    {
        if (!TryPlayer(session, out var player))
            return;
        var list = _quests.List(player.Quests);
        var active = list.Active.Select(entry => new QuestJournalEntryMsg
        {
            QuestId = entry.QuestId,
            Name = entry.Name,
            State = entry.State,
            Cond = entry.Cond,
            ProgressFlags = entry.ProgressFlags,
            JournalWord = entry.JournalWord,
            Repeatable = entry.Repeatable
        }).ToArray();
        if (NetBridge != null)
        {
            var questList = new QuestListMsg
            {
                Active = active,
                CompletedMask = list.CompletedMask ?? [],
                CompletedQuestIds = list.CompletedQuestIds ?? [],
                MaxActive = list.MaxActive,
                RewardSets = (list.RewardSets ?? []).Select(ToRewardSetMsg).ToArray()
            };
            NetBridge.FanoutQuestList([session.ObjectId], questList);
        }
    }

    /// <summary>
    /// Mobius <c>EnterWorld.loadTutorial</c>: after the enter burst, the tutorial state hears <c>UC</c>. Quest arrows and NPC
    /// marks are client decisions (QuestTreeWnd.UpdateTargetInfo, APawn::IsShowQuestMark), not replayed here.
    /// </summary>
    internal void NetEnterWorldTutorial(ZoneSession session)
    {
        if (TryPlayer(session, out var player))
            WithDeferredInventoryPersist(() =>
            {
                NotifyTutorial(player, TutorialScript.EnterWorld);
                NetEnterWorldShadowSense(session);
                NetEnterWorldRestoreAutoShots(session);
                return 0;
            });
    }

    /// <summary>
    /// Quest journal rows for the live player, for the Net enter-world burst. Mobius sends its journal on the
    /// first <c>RequestQuestList</c>; the Net client shows the window on the menu button, so sending it with the
    /// rest of the enter packet leaves the tabs filled even if the player opens the window before the reply lands.
    /// </summary>
    internal QuestListMsg NetQuestList(ZoneSession session)
    {
        if (!TryPlayer(session, out var player))
            return new QuestListMsg();
        return NetQuestList(player);
    }

    internal QuestListMsg NetQuestList(ZoneEntity player)
    {
        var list = _quests.List(player.Quests);
        return new QuestListMsg
        {
            Active = list.Active.Select(entry => new QuestJournalEntryMsg
            {
                QuestId = entry.QuestId,
                Name = entry.Name ?? "",
                State = entry.State,
                Cond = entry.Cond,
                ProgressFlags = entry.ProgressFlags,
                JournalWord = entry.JournalWord,
                Repeatable = entry.Repeatable
            }).ToArray(),
            CompletedMask = list.CompletedMask ?? [],
            CompletedQuestIds = list.CompletedQuestIds ?? [],
            MaxActive = list.MaxActive,
            RewardSets = (list.RewardSets ?? []).Select(ToRewardSetMsg).ToArray()
        };
    }

    static QuestJournalRewardSetMsg ToRewardSetMsg(QuestJournalRewardSet set) => new()
    {
        QuestId = set.QuestId,
        Rows = set.Rows.Select(r => new QuestJournalRewardMsg
        {
            Kind = (byte)r.Kind,
            ItemId = r.ItemId,
            Count = r.Count,
            Label = r.Label
        }).ToArray()
    };

    void LoadQuestProgress(ZoneSession session, ZoneEntity entity, CharacterRecord? stored = null)
    {
        entity.Quests = new QuestJournal();
        if (stored == null)
            return;
        entity.Exp = stored.Exp;
        entity.Sp = stored.Sp;
        entity.Quests = QuestJournal.Load(stored.Quests);
        _quests.ResetSpawnVars(entity.Quests);
    }

    /// <summary>
    /// Mobius-style kill reward. <c>Attackable.calculateRewards</c> splits the template exp/SP between every attacker
    /// inside <c>ALT_PARTY_RANGE</c> by its share of the damage; a party pools its damage, takes the
    /// <c>Party.BONUS_EXP_SP</c> bonus and divides the pool by level². Each rewarded player then gets
    /// SystemMessage 95, a StatusUpdate and a full UserInfo.
    /// </summary>
}

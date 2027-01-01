using Fineage.Game.Quests;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    public Task<string?> TrySkillUseAsync(
        ZoneSession session,
        int skillId,
        int targetObjectId,
        CancellationToken ct,
        bool ctrlPressed = false)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");

        // Skill use may spoil/sweep/consume → SaveInventory after the change (B8).
        // Mobius checkUseMagicConditions / checkDoCastConditions refuse with SystemMessage +
        // ActionFailed ONLY: no packet touches movement, the run just continues on both sides.
        // The coded error below is the ActionFailed equivalent (CombatPacketHandler sends it as
        // Reject); there is deliberately no MoveState resend here — retail never re-sends it.
        return Task.FromResult(WithDeferredInventoryPersist(
            () => TrySkillUse(session, new SkillUseIntent(skillId, targetObjectId, ctrlPressed))));
    }

    /// <summary>
    /// Trainer mode (Interlude / Mobius parity). <c>true</c> (default): only <c>autoGet</c> rows are free; NPC tree
    /// rows must be bought with SP at a trainer. <c>false</c>: NPC-learned tree skills are granted free at level
    /// (pre-trainer Fineage behaviour). Supplied once at construction through the mandatory <c>trainerSpLearn</c>
    /// argument by the composition root, which reads <c>FINEAGE_TRAINER_SP_LEARN</c> via
    /// <see cref="ResolveTrainerSpLearnFromEnv"/> (<c>FINEAGE_TRAINER_SP_LEARN</c>: unset/`1`/`true` → on;
    /// `0`/`false` → off). Read-only afterwards: a world's trainer mode cannot change under a live session, and a
    /// caller that needs the other mode passes it in (same seam as <c>expertisePenalty</c>).
    /// Learned skills are persisted either way (<c>character_skills</c>).
    /// </summary>
    public bool TrainerSpLearn { get; }

    /// <summary>Effective boot value from <c>FINEAGE_TRAINER_SP_LEARN</c> (default on).</summary>
    public static bool ResolveTrainerSpLearnFromEnv() =>
        ParseTrainerSpLearn(Environment.GetEnvironmentVariable("FINEAGE_TRAINER_SP_LEARN"));

    /// <summary>
    /// Pure parse of the boot value: unset → on (production default), <c>0</c>/<c>false</c>/<c>off</c> → off,
    /// <c>1</c>/<c>true</c>/<c>on</c> → on, anything else is a config error. Split from the env read so a test
    /// asserts the contract without mutating the process environment every parallel world is about to read.
    /// </summary>
    public static bool ParseTrainerSpLearn(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return true;
        if (raw is "0" or "false" or "False" or "FALSE" or "off" or "OFF")
            return false;
        if (raw is "1" or "true" or "True" or "TRUE" or "on" or "ON")
            return true;
        throw new InvalidOperationException(
            $"FINEAGE_TRAINER_SP_LEARN={raw} is not a boolean; use 1/true/on or 0/false/off.");
    }

    /// <summary>One-line boot diagnostic for the resolved trainer-learn mode (no secrets).</summary>
    public static string DescribeTrainerSpLearnMode(bool enabled) =>
        enabled
            ? "trainer-learn=mobius (NPC tree skills cost SP; only autoGet free; FINEAGE_TRAINER_SP_LEARN default on)"
            : "trainer-learn=free-grants (NPC tree skills free at level; FINEAGE_TRAINER_SP_LEARN=0)";

    /// <summary>
    /// Rebuild the live skill book from the class auto-tree + persisted learned rows.
    /// Does <b>not</b> clear <see cref="ZoneEntity.ClanSkills"/> — those come from the clan (Mobius
    /// <c>Clan.addSkillEffects</c>) and are merged at fold time via <c>PassiveSkillLevels</c>.
    /// Skill enchant: when EnchantSkill updates a learned level, that higher level lands here through
    /// <see cref="ZoneEntity.LearnedSkills"/> and is what <c>skill-passives.json</c> ValueAt uses.
    /// </summary>
    internal void RefreshKnownSkills(ZoneEntity entity)
    {
        entity.KnownSkills.Clear();
        foreach (var row in PlayerSkillBook.AutoSkills(_game.SkillTrees, _game.Skills, entity.ClassId, entity.Level, _game.Classes,
                     includeNpcSkills: !TrainerSpLearn))
            entity.KnownSkills[row.SkillId] = row.Level;
        foreach (var pair in entity.LearnedSkills)
        {
            // Saved rows were checked at enter (StoredStateAudit); a learned id without a skill is a bug, not data.
            _game.Skills.Require(pair.Key);
            if (!entity.KnownSkills.TryGetValue(pair.Key, out int have) || have < pair.Value)
                entity.KnownSkills[pair.Key] = pair.Value;
        }

        AddStatusSkills(entity);
        SyncSiegeSkills(entity, entity.ClanId == 0 ? null : ClanOf(entity.ObjectId));
        RefreshGradePenalty(entity);
        // Passive runSpd masteries (Quick Step, Agile Movement, armor sets) are part of the live run speed.
        RefreshRunSpeed(entity);
        // Mobius addStatFuncs/removeStatFuncs on a skill learn/removal: the passive fold changed, so the speed
        // pair is re-announced to the knownlist (#1230). Silent when nothing moved or the body is not spawned.
        MarkStatsDirty(entity);
    }

    internal string? TrainerService(ZoneSession session, string intent, int skillId = -1, int npcObjectId = 0)
    {
        using (_affinity.Step())
        {
            if (!_byId.TryGetValue(session.ObjectId, out var player))
                return "world";
            var npc = new ZoneEntity { Kind = ZoneEntityKind.Npc, NpcId = 30157, Name = "Greenis", ObjectId = npcObjectId };
            return intent == NpcServiceIntent.SkillList
                ? ShowTrainerSkills(session, player, npc)
                : LearnTrainerSkill(session, player, npc, skillId);
        }
    }

    /// <summary>
    /// Mobius <c>RequestAcquireSkillInfo</c> (the confirmation page) and <c>RequestAcquireSkill</c> (the purchase)
    /// straight from the trainer window, without a bypass round trip.
    /// </summary>
    public Task<string?> TryAcquireSkillAsync(ZoneSession session, int skillId, int level, int skillType, bool informing, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        if (skillId <= 0 || level <= 0)
            return Task.FromResult<string?>("bad_request");

        // Trainer purchase can consume SP items / update bag → SaveInventory after the change (B8).
        return Task.FromResult(WithDeferredInventoryPersist(() =>
        {
            if (!_byId.TryGetValue(session.ObjectId, out var player) || player.Session == null)
                return "world";
            if (player.Dead)
                return InventoryProtocol.Dead;
            if (skillType == FishingProtocol.AcquireSkillTypeFishing)
            {
                if (informing)
                {
                    PublishFishingSkillInfo(player, skillId, level);
                    return null;
                }
                return LearnFishingSkill(session, player, skillId, level);
            }
            if (skillType == AcquireSkillTypePledge)
            {
                if (informing)
                {
                    PublishPledgeSkillInfo(player, skillId, level);
                    return null;
                }
                return LearnPledgeSkill(session, player, skillId, level);
            }
            if (skillType == AcquireSkillTypeTransfer)
            {
                if (informing)
                {
                    PublishTransferSkillInfo(session, player, skillId, level);
                    return null;
                }
                return LearnTransferSkill(session, player, skillId, level);
            }
            if (skillType != AcquireSkillTypeUsual)
                return "bad_request";
            if (informing)
            {
                PublishAcquireSkillInfo(session, player, skillId, level, skillType);
                return null;
            }

            return LearnTrainerSkill(session, player, TrainerNpcOf(session), skillId);
        }));
    }

    /// <summary>The trainer this player last opened, or a stand-in so the gate does not need the NPC in range.</summary>
    ZoneEntity TrainerNpcOf(ZoneSession session) =>
        _byId.TryGetValue(session.TrainerNpcId, out var npc) && npc.Kind == ZoneEntityKind.Npc
            ? npc
            : new ZoneEntity { Kind = ZoneEntityKind.Npc, NpcId = 0, Name = "Trainer", ObjectId = 0 };

    void LoadLearnedSkills(ZoneEntity entity, Fineage.Accounts.CharacterRecord? stored)
    {
        entity.LearnedSkills.Clear();
        foreach (var s in stored?.LearnedSkills ?? [])
        {
            if (s.IsValid)
                entity.LearnedSkills[s.SkillId] = s.Level;
        }
    }

    string? ShowTrainerSkills(ZoneSession session, ZoneEntity player, ZoneEntity npc)
    {
        var rows = TrainerSkills.Available(_game.SkillTrees, _game.Skills, player.ClassId, player.Level, player.KnownSkills, _game.Classes);
        if (!TrainerSpLearn && rows.Count == 0)
        {
            var html = new System.Text.StringBuilder("<html><body>%npcname%:<br>");
            html.Append("In this world your class skills come to you on their own when they reach their level.<br>");
            int next = TrainerSkills.NextLearnLevel(_game.SkillTrees, player.ClassId, player.Level, _game.Classes);
            if (next > 0)
                html.Append("Your next new skill arrives at level ").Append(next).Append('.');
            html.Append("</body></html>");
            SendHtml(session, player, npc, html.ToString());
            return null;
        }

        // Mobius Folk.showSkillList -> AcquireSkillList: the trainer window is the primary surface on Net.
        session.TrainerNpcId = npc.ObjectId;
        PublishAcquireSkillList(session, player, rows);
        if (rows.Count == 0)
        {
            int next = TrainerSkills.NextLearnLevel(_game.SkillTrees, player.ClassId, player.Level, _game.Classes);
            // Mobius SystemMessage 607 "You do not have any further skills to learn. Come back when you have reached Level S1."
            SendHtml(session, player, npc, NothingToLearnHtml(next));
            return null;
        }

        // The HTML list stays for clients without the acquire window; it links the same learn_skill bypass.
        SendHtml(session, player, npc, TrainerListHtml(player, rows));
        return null;
    }

    static string NothingToLearnHtml(int nextLevel) =>
        new System.Text.StringBuilder("<html><body>%npcname%:<br>")
            .Append(nextLevel > 0
                ? $"There is nothing more I can teach you now. Come back at level {nextLevel}."
                : "There is nothing more I can teach you.")
            .Append("</body></html>")
            .ToString();

    string TrainerListHtml(ZoneEntity player, IReadOnlyList<LearnableSkill> rows)
    {
        var html = new System.Text.StringBuilder("<html><body>%npcname%:<br>");
        html.Append("SP: ").Append(player.Sp).Append("<br>");
        foreach (var r in rows)
        {
            string name = _game.Skills.Require(r.SkillId).Name;
            html.Append("<a action=\"bypass -h npc_%objectId%_learn_skill ").Append(r.SkillId).Append("\">")
                .Append(HtmlText(name)).Append(" Lv ").Append(r.Level).Append(" - ").Append(r.LevelUpSp).Append(" SP</a><br>");
        }

        html.Append("</body></html>");
        return html.ToString();
    }

    /// <summary>
    /// Mobius <c>AcquireSkillList</c> (<c>AcquireSkillType.USUAL</c>): one row per offer with the next level, the
    /// skill's highest level in the class tree and the SP price. Requirement bit 1 is Mobius' "previous level learned".
    /// </summary>
    void PublishAcquireSkillList(ZoneSession session, ZoneEntity player, IReadOnlyList<LearnableSkill> rows)
    {
        if (NetBridge == null || session.ObjectId <= 0)
            return;
        var entries = new AcquireSkillEntryMsg[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            entries[i] = new AcquireSkillEntryMsg
            {
                SkillId = row.SkillId,
                NextLevel = row.Level,
                MaxLevel = MaxTreeLevel(player.ClassId, row.SkillId, row.Level),
                SpCost = row.LevelUpSp,
                // Mobius Folk.showSkillList passes 0; the previous-level rule is the client's own display hint.
                Requirements = row.Items.Count > 0 ? 2 : 0
            };
        }

        NetBridge.FanoutAcquireSkillList([player.ObjectId], new AcquireSkillListMsg
        {
            SkillType = AcquireSkillTypeUsual,
            Skills = entries
        });
    }

    /// <summary>Mobius <c>AcquireSkillType.USUAL</c> ordinal.</summary>
    internal const int AcquireSkillTypeUsual = 0;

    /// <summary>SystemMessage 276 "You do not have the necessary materials or prerequisites to learn this skill."</summary>
    internal const int PrerequisiteMessageId = 276;

    /// <summary>SystemMessage 2208 "You do not meet the skill level requirements."</summary>
    internal const int SkillLevelRequirementMessageId = 2208;

    /// <summary>Highest <c>level</c> the class chain's tree lists for this skill (Mobius <c>getMaxLevel</c>).</summary>
    int MaxTreeLevel(int classId, int skillId, int fallback)
    {
        int max = fallback;
        IReadOnlyList<int> chain = _game.Classes != null && _game.Classes.TryGet(classId, out _)
            ? _game.Classes.ParentChain(classId)
            : [classId];
        foreach (int chainClassId in chain)
        {
            var tree = _game.SkillTrees.FindClass(chainClassId);
            if (tree == null)
                continue;
            foreach (var e in tree.Skills)
            {
                if (e.SkillId == skillId && e.Level > max)
                    max = e.Level;
            }
        }

        return max;
    }

}

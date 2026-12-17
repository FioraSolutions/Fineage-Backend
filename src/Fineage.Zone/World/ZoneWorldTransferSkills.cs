using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Quests;
using Fineage.Game.Shops;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Inventory;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>AcquireSkillType.TRANSFER</c> ordinal (Interlude client + High Five HealerTrainer).</summary>
    internal const int AcquireSkillTypeTransfer = 5;

    /// <summary>Mobius <c>PlayerConfig.FEE_DELETE_TRANSFER_SKILLS</c> default (10M adena).</summary>
    internal const int FeeDeleteTransferSkills = 10_000_000;

    /// <summary>Mobius <c>SystemMessageId.THERE_ARE_NO_OTHER_SKILLS_TO_LEARN</c> (750).</summary>
    const int SysMsgNoOtherSkillsToLearn = 750;

    const int HolyPomanderCardinal = 15307;
    const int HolyPomanderEvaSaint = 15308;
    const int HolyPomanderShillienSaint = 15309;

    string? TryUseTransferCertificate(ZoneSession session, ZoneEntity player, ItemInstance item)
    {
        if (!_game.TransferSkillTrees.IsKnownCertificate(item.ItemId))
            return RefuseUnknownTransferCertificate(session, item.ItemId, player.ObjectId);

        return LearnTransferSkillFromItem(session, player, item);
    }

    /// <summary>Test hook for certificate ids that are not in <c>skill-transfer-trees.json</c>.</summary>
    internal string? RefuseUnknownTransferCertificateForTest(ZoneSession session, int certificateItemId) =>
        RefuseUnknownTransferCertificate(session, certificateItemId, session.ObjectId);

    string? RefuseUnknownTransferCertificate(ZoneSession session, int certificateItemId, int playerObjectId)
    {
        ZoneLog.Warn($"transfer certificate unknown itemId={certificateItemId} object={playerObjectId}");
        SelfLine(session, 129, "This item cannot be used.");
        return null;
    }

    string? LearnTransferSkillFromItem(ZoneSession session, ZoneEntity player, ItemInstance item)
    {
        var row = TransferSkills.NextForCertificate(
            _game.TransferSkillTrees,
            _game.Skills,
            _game.Classes,
            player.ClassId,
            player.Level,
            item.ItemId,
            player.KnownSkills);
        if (row == null)
        {
            SelfLine(session, 129, "This item cannot be used.");
            return null;
        }

        return CompleteTransferLearn(session, player, row.Value, item.ObjectId, item.ItemId);
    }

    string? LearnTransferSkill(ZoneSession session, ZoneEntity player, int skillId, int level)
    {
        var row = FindTransferSkillRow(player, skillId, level);
        if (row == null)
            return "bad_request";
        return CompleteTransferLearn(session, player, row.Value, consumeObjectId: 0, expectedCertificateId: 0);
    }

    TransferSkillEntry? FindTransferSkillRow(ZoneEntity player, int skillId, int level)
    {
        int treeClassId = TransferSkills.ResolveTreeClassId(_game.Classes, player.ClassId);
        var entry = TransferSkills.FindEntry(_game.TransferSkillTrees, treeClassId, skillId, level);
        if (entry == null)
            return null;
        if (entry.Value.GetLevel > player.Level)
            return null;
        if (player.KnownSkills.ContainsKey(skillId))
            return null;
        if (_game.Skills.Find(skillId) == null)
            return null;
        return entry;
    }

    string? CompleteTransferLearn(
        ZoneSession session,
        ZoneEntity player,
        TransferSkillEntry row,
        int consumeObjectId,
        int expectedCertificateId)
    {
        if (row.GetLevel > player.Level)
        {
            Notice(session, SkillLevelRequirementMessageId, "You do not meet the skill level requirements.");
            return null;
        }

        if (player.KnownSkills.ContainsKey(row.SkillId))
            return "bad_request";

        if (!_game.TransferSkillTrees.IsKnownCertificate(row.CertificateItemId))
            return RefuseUnknownTransferCertificate(session, row.CertificateItemId, player.ObjectId);

        if (expectedCertificateId > 0 && row.CertificateItemId != expectedCertificateId)
        {
            Notice(session, PrerequisiteMessageId,
                "You do not have the necessary materials or prerequisites to learn this skill.");
            return null;
        }

        var inventory = player.Inventory!;
        if (inventory.CountOf(row.CertificateItemId) < row.Count)
        {
            Notice(session, PrerequisiteMessageId,
                "You do not have the necessary materials or prerequisites to learn this skill.");
            return null;
        }

        if (!RecordBagChange(
                player,
                LedgerTxKind.TrainerSkillLearn,
                Fees,
                () =>
                {
                    var touches = new List<BagTouch>();
                    if (consumeObjectId > 0)
                    {
                        var stack = inventory.Find(consumeObjectId);
                        if (stack == null || stack.ItemId != row.CertificateItemId || stack.Count < row.Count)
                            return false;
                    }
                    if (!inventory.TryTake(row.CertificateItemId, row.Count, touches))
                        return false;

                    if (touches.Count > 0)
                    {
                        SaveInventory(session, inventory);
                    }

                    return true;
                },
                _ => row.SkillId))
        {
            return "bad_request";
        }

        player.LearnedSkills[row.SkillId] = row.Level;
        RefreshKnownSkills(player);
        _persist.ReplaceLearnedSkills(session,
            player.LearnedSkills.Select(p => new Fineage.Accounts.StoredSkill(p.Key, p.Value)).ToList());
        NetBridge?.FanoutSkillList([session.ObjectId], Fineage.Zone.Net.NetEnterWorldProjector.BuildSkills(player, NowUnixMs()));
        string skillName = _game.Skills.Require(row.SkillId).Name;
        Notice(session, 277, $"You have earned {skillName}.");
        ZoneLog.Info($"transfer skill object={player.ObjectId} skill={row.SkillId} lvl={row.Level} cert={row.CertificateItemId}");
        return null;
    }

    void PublishTransferSkillInfo(ZoneSession session, ZoneEntity player, int skillId, int level)
    {
        if (NetBridge == null || session.ObjectId <= 0)
            return;
        var row = FindTransferSkillRow(player, skillId, level);
        if (row == null)
            return;

        var requirements = new[]
        {
            new AcquireSkillRequirementMsg
            {
                Type = 99,
                ItemId = row.Value.CertificateItemId,
                Count = row.Value.Count,
                Unk = 50
            }
        };

        NetBridge.FanoutAcquireSkillInfo([player.ObjectId], new AcquireSkillInfoMsg
        {
            SkillId = row.Value.SkillId,
            Level = row.Value.Level,
            SpCost = 0,
            SkillType = AcquireSkillTypeTransfer,
            Requirements = requirements
        });
    }

    /// <summary>
    /// Mobius High Five <c>HealerTrainer</c> / <c>SkillTreeData.getAvailableTransferSkills</c>: open the transfer
    /// acquire window or SystemMessage 750 when the tree has nothing left to offer.
    /// </summary>
    string? HealerTrainerSkillTransferLearn(ZoneSession session, ZoneEntity player)
    {
        var rows = TransferSkills.Available(
            _game.TransferSkillTrees,
            _game.Skills,
            _game.Classes,
            player.ClassId,
            player.Level,
            player.KnownSkills);
        if (rows.Count == 0)
        {
            NotifyLine(player.ObjectId, SysMsgNoOtherSkillsToLearn, "There are no other skills to learn.");
            return null;
        }

        PublishTransferAcquireSkillList(session, player, rows);
        return null;
    }

    /// <summary>
    /// Mobius High Five <c>HealerTrainer.SkillTransferCleanse</c>: refuse low adena (CT0 uses a plain message),
    /// refuse while a Holy Pomander remains in the bag, else strip transfer-tree skills, refund pomanders, pay fee once.
    /// </summary>
    string? HealerTrainerSkillTransferCleanse(ZoneSession session, ZoneEntity player, ZoneEntity npc)
    {
        var inventory = player.Inventory!;
        if (inventory.CountOf(ShopTrade.AdenaItemId) < FeeDeleteTransferSkills)
        {
            // Mobius CT_0 Interlude: player.sendMessage (no SystemMessageId on that chronicle).
            NotifyLine(player.ObjectId, 0, "You cannot reset the Skill Link because there is not enough Adena.");
            return null;
        }

        if (PlayerCarriesHolyPomander(player.ClassId, inventory))
            return SendHealerTrainerPage(session, player, npc, "cleanse-no_skills.htm");

        int treeClassId = TransferSkills.ResolveTreeClassId(_game.Classes, player.ClassId);
        var tree = _game.TransferSkillTrees.FindClass(treeClassId);
        if (tree == null)
            return SendHealerTrainerPage(session, player, npc, "cleanse-no_skills.htm");

        var removed = new List<TransferSkillEntry>();
        foreach (var row in tree.Skills)
        {
            if (player.LearnedSkills.ContainsKey(row.SkillId))
                removed.Add(row);
        }

        if (removed.Count == 0)
            return SendHealerTrainerPage(session, player, npc, "cleanse-no_skills.htm");

        int pomanderId = HolyPomanderForThirdClass(player.ClassId);
        long pomandersBack = removed.Sum(r => (long)r.Count);
        if (pomanderId <= 0 || pomandersBack <= 0)
        {
            ZoneLog.Error(
                $"[npc-script] HealerTrainer cleanse class {player.ClassId} removed {removed.Count} transfer skills but has no pomander mapping");
            return SendHealerTrainerPage(session, player, npc, "cleanse-no_skills.htm");
        }

        if (!RecordBagChange(
                player,
                LedgerTxKind.TrainerSkillLearn,
                Fees,
                () =>
                {
                    var touches = new List<BagTouch>();
                    if (inventory.CountOf(ShopTrade.AdenaItemId) < FeeDeleteTransferSkills)
                        return false;
                    if (!inventory.TryTake(ShopTrade.AdenaItemId, FeeDeleteTransferSkills, touches))
                        return false;
                    foreach (var row in removed)
                        player.LearnedSkills.Remove(row.SkillId);
                    var before = new HashSet<int>(inventory.Items.Select(i => i.ObjectId));
                    foreach (var piece in inventory.AddPieces(pomanderId, (int)pomandersBack))
                        touches.Add(new BagTouch(before.Contains(piece.ObjectId) ? BagTouchKind.Modify : BagTouchKind.Add, piece));
                    if (touches.Count > 0)
                        SaveInventory(session, inventory);
                    return true;
                },
                _ => pomanderId))
        {
            return "bad_request";
        }

        RefreshKnownSkills(player);
        _persist.ReplaceLearnedSkills(session,
            player.LearnedSkills.Select(p => new Fineage.Accounts.StoredSkill(p.Key, p.Value)).ToList());
        NetBridge?.FanoutSkillList([session.ObjectId], Fineage.Zone.Net.NetEnterWorldProjector.BuildSkills(player, NowUnixMs()));
        return null;
    }

    void PublishTransferAcquireSkillList(ZoneSession session, ZoneEntity player, IReadOnlyList<TransferSkillEntry> rows)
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
                MaxLevel = row.Level,
                SpCost = 0,
                Requirements = 2
            };
        }

        NetBridge.FanoutAcquireSkillList([player.ObjectId], new AcquireSkillListMsg
        {
            SkillType = AcquireSkillTypeTransfer,
            Skills = entries
        });
    }

    static bool PlayerCarriesHolyPomander(int classId, Fineage.Game.PlayerInventory inventory)
    {
        int itemId = HolyPomanderForThirdClass(classId);
        return itemId > 0 && inventory.CountOf(itemId) > 0;
    }

    static int HolyPomanderForThirdClass(int classId) =>
        classId switch
        {
            97 => HolyPomanderCardinal,
            105 => HolyPomanderEvaSaint,
            111 => HolyPomanderShillienSaint,
            _ => 0
        };
}
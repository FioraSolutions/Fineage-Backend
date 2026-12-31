using Fineage.LoadTest.Bot;
using Fineage.Net.Contract;
using Fineage.Protocol;

namespace Fineage.QaBots.Sdk;

public static class QaWorldProjector
{
    const int PaperdollSlots = 17;

    public static QaWorldSnapshot Project(FineageBotClient bot)
    {
        var tracker = bot.ObservationLog.Tracker;
        int level = 1;
        int classId = bot.Scenario.ClassId;
        int curMp = 0;
        int maxMp = 0;
        long exp = 0;
        int sp = 0;
        bool inParty = false;
        int? clanId = null;
        var bag = BuildBag(bot, ref level, ref classId, ref curMp, ref maxMp, ref exp, ref sp, ref inParty, ref clanId);
        var quests = bot.ObservationLog.Tracker.ActiveQuests
            .Select(q => new QaQuestEntry(q.QuestId, q.State, q.Cond, q.Name))
            .ToList();
        if (!tracker.Entities.TryGetValue(tracker.SelfEntityValue, out var self))
        {
            return new QaWorldSnapshot(
                bot.SelfObjectId,
                bot.SpawnX,
                bot.SpawnY,
                bot.SpawnZ,
                0,
                0,
                curMp,
                maxMp,
                level,
                classId,
                exp,
                sp,
                inParty,
                clanId,
                bag,
                quests,
                DateTimeOffset.UtcNow);
        }

        return new QaWorldSnapshot(
            bot.SelfObjectId,
            self.X,
            self.Y,
            self.Z,
            self.CurHp,
            self.MaxHp,
            curMp,
            maxMp,
            level,
            classId,
            exp,
            sp,
            inParty,
            clanId,
            bag,
            quests,
            DateTimeOffset.UtcNow);
    }

    static QaEquippedSnapshot BuildBag(
        FineageBotClient bot,
        ref int level,
        ref int classId,
        ref int curMp,
        ref int maxMp,
        ref long exp,
        ref int sp,
        ref bool inParty,
        ref int? clanId)
    {
        var equipped = new List<QaBagEntry>();
        var inventory = new List<QaBagEntry>();
        long adena = bot.Bag.Adena;

        foreach (var frame in bot.ObservationLog.Snapshot())
        {
            if (frame.Opcode == NetOpcode.StatusUpdate)
            {
                var st = NetCodec.DecodeStatusUpdate(frame.Payload);
                if (st.EntityValue != bot.ObservationLog.Tracker.SelfEntityValue)
                    continue;
                for (int i = 0; i < st.AttributeIds.Length && i < st.Values.Length; i++)
                {
                    switch (st.AttributeIds[i])
                    {
                        case InterludeStatus.Level:
                            level = Math.Max(1, st.Values[i]);
                            break;
                        case InterludeStatus.Exp:
                            exp = st.Values[i];
                            break;
                        case InterludeStatus.Sp:
                            sp = st.Values[i];
                            break;
                    }
                }
            }
            else if (frame.Opcode == NetOpcode.UserInfo)
            {
                var u = NetCodec.DecodeUserInfo(frame.Payload);
                if ((ulong)(uint)bot.SelfObjectId == u.EntityValue)
                {
                    level = Math.Max(1, u.Level);
                    classId = u.ClassId;
                    curMp = u.CurMp;
                    maxMp = u.MaxMp;
                    exp = u.Exp;
                    sp = u.Sp;
                    if (u.Level > 0)
                        level = u.Level;
                    if (u.ClanId > 0)
                        clanId = u.ClanId;
                }
            }
            else if (frame.Opcode == NetOpcode.PartyMemberList)
                inParty = true;
        }

        ItemListNetMsg? lastList = null;
        var updates = new List<InventoryUpdateNetMsg>();
        foreach (var frame in bot.ObservationLog.Snapshot())
        {
            if (frame.Opcode == NetOpcode.ItemList)
                lastList = NetCodec.DecodeItemList(frame.Payload);
            else if (frame.Opcode == NetOpcode.InventoryUpdate)
                updates.Add(NetCodec.DecodeInventoryUpdate(frame.Payload));
        }

        if (lastList is not null)
            ApplyItemList(lastList, equipped, inventory, ref adena);
        ApplyUpdates(updates, equipped, inventory, ref adena);

        if (equipped.Count == 0 && inventory.Count == 0)
        {
            foreach (var (objectId, (itemId, count)) in bot.Bag.Items)
            {
                inventory.Add(new QaBagEntry(objectId, itemId, count, -1, ""));
                if (itemId == BotBagTracker.AdenaItemId)
                    adena = count;
            }
        }

        return new QaEquippedSnapshot(equipped, inventory, adena, level);
    }

    static void ApplyUpdates(
        List<InventoryUpdateNetMsg> updates,
        List<QaBagEntry> equipped,
        List<QaBagEntry> inventory,
        ref long adena)
    {
        var byObject = new Dictionary<int, QaBagEntry>();
        foreach (var e in inventory.Concat(equipped))
            byObject[e.ObjectId] = e;
        foreach (var update in updates)
        {
            foreach (var change in update.Changes ?? [])
            {
                if (change.Change == 3)
                {
                    byObject.Remove(change.ObjectId);
                    continue;
                }

                var entry = new QaBagEntry(
                    change.ObjectId,
                    change.ItemId,
                    change.Count,
                    change.EquippedSlot,
                    change.BodySlot);
                byObject[change.ObjectId] = entry;
            }
        }

        equipped.Clear();
        inventory.Clear();
        foreach (var entry in byObject.Values)
        {
            if (entry.ItemId == BotBagTracker.AdenaItemId)
                adena = entry.Count;
            if (entry.EquippedSlot >= 0 && entry.EquippedSlot < PaperdollSlots)
                equipped.Add(entry);
            else
                inventory.Add(entry);
        }
    }

    static void ApplyItemList(
        ItemListNetMsg list,
        List<QaBagEntry> equipped,
        List<QaBagEntry> inventory,
        ref long adena)
    {
        equipped.Clear();
        inventory.Clear();
        foreach (var row in list.Items ?? [])
        {
            if (row.Count <= 0)
                continue;
            var entry = new QaBagEntry(row.ObjectId, row.ItemId, row.Count, row.EquippedSlot, row.BodySlot);
            if (row.ItemId == BotBagTracker.AdenaItemId)
                adena = row.Count;
            if (row.EquippedSlot >= 0 && row.EquippedSlot < PaperdollSlots)
                equipped.Add(entry);
            else
                inventory.Add(entry);
        }
    }
}
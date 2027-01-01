using System.Text;

namespace Fineage.Game.Quests;

public sealed partial class QuestMachine
{
    bool TryOps(
        QuestJournal journal,
        PlayerInventory inventory,
        QuestDefinition quest,
        IReadOnlyList<QuestOp> ops,
        Plan plan,
        Func<double> roll,
        out QuestOutcome failure)
    {
        failure = new QuestOutcome();
        foreach (var op in ops)
        {
            switch (op)
            {
                case CreateOp:
                    if (plan.Phase == QuestPhase.Completed && plan.Present && !plan.Delete)
                    {
                        failure = Fail(QuestFailure.State, "That quest is already finished.", quest.Id, "",
                            lines: [Line(QuestNotice.AlreadyFinished, $"{quest.Name} is already finished.", quest.Name)]);
                        return false;
                    }

                    if (!plan.Present || plan.Delete)
                    {
                        plan.Present = true;
                        plan.Delete = false;
                        plan.Phase = QuestPhase.Created;
                        plan.Vars.Clear();
                    }

                    break;
                case StartOp:
                    if (!plan.Present || plan.Delete || plan.Phase != QuestPhase.Created)
                    {
                        if (plan.Phase == QuestPhase.Completed && plan.Present && !plan.Delete)
                        {
                            failure = Fail(QuestFailure.State, "That quest is already finished.", quest.Id, "",
                                lines: [Line(QuestNotice.AlreadyFinished, $"{quest.Name} is already finished.", quest.Name)]);
                            return false;
                        }

                        failure = Fail(QuestFailure.State, "That quest cannot be started.", quest.Id, "");
                        return false;
                    }

                    // Mobius Script / Quest(-1) setState(STARTED): no cond, no accept jingle, no journal slot.
                    if (quest.Hidden)
                    {
                        plan.Phase = QuestPhase.Started;
                        break;
                    }

                    if (VisibleStartedCount(journal) >= _catalog.MaxActive)
                    {
                        failure = Fail(QuestFailure.Limit, "You cannot take on any more quests.", quest.Id, "",
                            lines: [Line(QuestNotice.TooMany, "You cannot take on any more quests.")]);
                        return false;
                    }

                    plan.Phase = QuestPhase.Started;
                    plan.Vars[QuestProgress.CondVar] = "1";
                    plan.Sounds.Add(QuestSounds.Accept);
                    plan.Lines.Add(Line(QuestNotice.Acquired, $"You have acquired the quest {quest.Name}.", quest.Name));
                    break;
                case SetCondOp setCond:
                    if (!Started(plan))
                    {
                        failure = Fail(QuestFailure.State, "That quest has not been started.", quest.Id, "");
                        return false;
                    }

                    int previous = CondOf(plan);
                    plan.Vars[QuestProgress.CondVar] = setCond.Cond.ToString();
                    if (setCond.Cond > previous)
                        plan.Sounds.Add(QuestSounds.Middle);
                    break;
                case SetVarOp setVar:
                    if (!plan.Present || plan.Delete || plan.Phase == QuestPhase.Completed)
                    {
                        failure = Fail(QuestFailure.State, "That quest cannot be updated.", quest.Id, "");
                        return false;
                    }

                    if (setVar.Key == QuestProgress.CondVar)
                    {
                        int before = CondOf(plan);
                        plan.Vars[setVar.Key] = setVar.Value;
                        if (int.Parse(setVar.Value) > before && plan.Phase == QuestPhase.Started)
                            plan.Sounds.Add(QuestSounds.Middle);
                    }
                    else
                    {
                        plan.Vars[setVar.Key] = setVar.Value;
                    }

                    break;
                case TakeAllOp takeAll:
                    foreach (int itemId in takeAll.ItemIds)
                    {
                        int held = inventory.CountOf(itemId) + plan.Delta.GetValueOrDefault(itemId);
                        if (held > 0)
                            AddDelta(inventory, plan, itemId, -held);
                    }

                    break;
                case AddVarOp add:
                    {
                        if (!plan.Present || plan.Delete || plan.Phase == QuestPhase.Completed)
                        {
                            failure = Fail(QuestFailure.State, "That quest cannot be updated.", quest.Id, "");
                            return false;
                        }

                        long now = plan.Vars.TryGetValue(add.Key, out var raw) && long.TryParse(raw, out long parsed) ? parsed : 0;
                        plan.Vars[add.Key] = Math.Clamp(now + add.Delta, int.MinValue, int.MaxValue).ToString();
                        break;
                    }
                case UnsetVarOp unset:
                    if (!plan.Present || plan.Delete || plan.Phase == QuestPhase.Completed)
                    {
                        failure = Fail(QuestFailure.State, "That quest cannot be updated.", quest.Id, "");
                        return false;
                    }

                    plan.Vars.Remove(unset.Key);
                    break;
                case GiveItemOp give:
                    if (!AddDelta(inventory, plan, give.ItemId, give.Count))
                    {
                        failure = Fail(QuestFailure.BadRequest, "That reward does not fit in the bag.", quest.Id, "");
                        return false;
                    }

                    string itemName = _items.Get(give.ItemId).Name;
                    // Mobius giveItems (AbstractScript.java:2301-2343) only sends the "you have earned" system message;
                    // it plays no sound. ItemSound.quest_itemget belongs to giveItemRandomly's playSound argument
                    // (AbstractScript.java:2443) and to pickup, not to a flat reward, so no sound is planned here.
                    plan.Lines.Add(Line(
                        QuestNotice.ItemEarned,
                        $"You have earned {itemName} ({give.Count}).",
                        itemName,
                        give.Count.ToString()));
                    break;
                case GiveAdenaOp adena:
                    if (!AddDelta(inventory, plan, QuestCatalog.AdenaItemId, adena.Count))
                    {
                        failure = Fail(QuestFailure.BadRequest, "That reward does not fit in the bag.", quest.Id, "");
                        return false;
                    }

                    plan.Lines.Add(Line(
                        QuestNotice.Adena,
                        $"You have obtained {adena.Count} Adena.",
                        adena.Count.ToString()));
                    break;
                case GiveExpSpOp exp:
                    if (plan.Exp > long.MaxValue - exp.Exp)
                        plan.Exp = long.MaxValue;
                    else
                        plan.Exp += exp.Exp;
                    if (plan.Sp > int.MaxValue - exp.Sp)
                        plan.Sp = int.MaxValue;
                    else
                        plan.Sp += exp.Sp;
                    plan.Lines.Add(Line(
                        QuestNotice.ExpSp,
                        $"You have earned {exp.Exp} experience and {exp.Sp} SP.",
                        exp.Exp.ToString(),
                        exp.Sp.ToString()));
                    break;
                case TakeItemOp take:
                    if (!AddDelta(inventory, plan, take.ItemId, -take.Count))
                    {
                        failure = Fail(QuestFailure.Item, "You do not have the required item.", quest.Id, "");
                        return false;
                    }

                    break;
                case CompleteOp:
                    if (!Started(plan))
                    {
                        failure = Fail(QuestFailure.State, "That quest has not been started.", quest.Id, "");
                        return false;
                    }

                    if (quest.Repeatable)
                        plan.Delete = true;
                    else
                    {
                        plan.Phase = QuestPhase.Completed;
                        plan.Vars.Clear();
                        plan.Delete = false;
                        plan.Present = true;
                    }

                    WipeQuestItems(quest, inventory, plan);
                    if (quest.Hidden)
                        break;
                    plan.Sounds.Add(QuestSounds.Finish);
                    plan.Lines.Add(Line(QuestNotice.Completed, $"{quest.Name} is complete.", quest.Name));
                    break;
                case ExitOp:
                    if (!Started(plan))
                    {
                        failure = Fail(QuestFailure.State, "That quest has not been started.", quest.Id, "");
                        return false;
                    }

                    plan.Delete = true;
                    WipeQuestItems(quest, inventory, plan);
                    plan.Sounds.Add(QuestSounds.GiveUp);
                    break;
                case DropItemOp drop:
                    {
                        if (!Started(plan))
                            break;
                        // Mobius ``else if``: this drop is the fallback of an earlier one, so it only rolls when the
                        // earlier drop did not give its item this action.
                        if (drop.ElseOf is int elseOf && plan.Drops.Contains(elseOf))
                            break;
                        int have = inventory.CountOf(drop.ItemId) + plan.Delta.GetValueOrDefault(drop.ItemId);
                        if (drop.Limit > 0 && have >= drop.Limit)
                            break;
                        if (roll() >= drop.Chance)
                            break;
                        int add = drop.Limit > 0 ? Math.Min(drop.Count, drop.Limit - have) : drop.Count;
                        if (!AddDelta(inventory, plan, drop.ItemId, add))
                            break;
                        plan.Drops.Add(drop.ItemId);
                        if (drop.Limit > 0 && have + add >= drop.Limit)
                        {
                            plan.Sounds.Add(QuestSounds.Middle);
                            if (drop.CondAtLimit is int atLimit)
                                plan.Vars[QuestProgress.CondVar] = atLimit.ToString();
                        }
                        else
                        {
                            plan.Sounds.Add(QuestSounds.ItemGet);
                        }

                        break;
                    }
                case CondAtItemsOp condAtItems:
                    {
                        // Mobius giveItem(player, qs, item, getRegisteredItemIds()): cond once the whole set is held.
                        if (!Started(plan))
                            break;
                        bool all = true;
                        foreach (int itemId in condAtItems.ItemIds)
                        {
                            if (inventory.CountOf(itemId) + plan.Delta.GetValueOrDefault(itemId) <= 0)
                            {
                                all = false;
                                break;
                            }
                        }

                        if (all && CondOf(plan) < condAtItems.Cond)
                        {
                            plan.Vars[QuestProgress.CondVar] = condAtItems.Cond.ToString();
                            if (!plan.Sounds.Contains(QuestSounds.Middle))
                                plan.Sounds.Add(QuestSounds.Middle);
                        }

                        break;
                    }
                case SellItemsOp sell:
                    {
                        long pay = 0;
                        int total = 0;
                        foreach (var (itemId, adena) in sell.Items)
                        {
                            int have = inventory.CountOf(itemId) + plan.Delta.GetValueOrDefault(itemId);
                            if (have <= 0)
                                continue;
                            AddDelta(inventory, plan, itemId, -have);
                            total += have;
                            pay += (long)have * adena;
                        }

                        if (total == 0)
                        {
                            failure = Fail(QuestFailure.Item, "You do not have the required item.", quest.Id, "");
                            return false;
                        }

                        if (total >= sell.BonusMin && sell.BonusAdena > 0)
                            pay += sell.BonusAdena;
                        int payInt = (int)Math.Min(int.MaxValue, pay);
                        if (payInt > 0 && AddDelta(inventory, plan, QuestCatalog.AdenaItemId, payInt))
                            plan.Lines.Add(Line(QuestNotice.Adena, $"You have obtained {payInt} Adena.", payInt.ToString()));
                        break;
                    }
                case ExchangeAllOp exchange:
                    {
                        int handed = inventory.CountOf(exchange.ItemId) + plan.Delta.GetValueOrDefault(exchange.ItemId);
                        if (handed <= 0)
                        {
                            failure = Fail(QuestFailure.Item, "You do not have the required item.", quest.Id, "");
                            return false;
                        }

                        AddDelta(inventory, plan, exchange.ItemId, -handed);
                        int reward = handed * exchange.Per;
                        if (!AddDelta(inventory, plan, exchange.RewardItemId, reward))
                        {
                            failure = Fail(QuestFailure.BadRequest, "That reward does not fit in the bag.", quest.Id, "");
                            return false;
                        }

                        string rewardName = _items.Get(exchange.RewardItemId).Name;
                        plan.Sounds.Add(QuestSounds.ItemGet);
                        plan.Lines.Add(Line(QuestNotice.ItemEarned, $"You have earned {rewardName} ({reward}).", rewardName, reward.ToString()));
                        if (exchange.BonusAdena > 0 && handed >= exchange.BonusMin)
                        {
                            AddDelta(inventory, plan, QuestCatalog.AdenaItemId, exchange.BonusAdena);
                            plan.Lines.Add(Line(QuestNotice.Adena, $"You have obtained {exchange.BonusAdena} Adena.", exchange.BonusAdena.ToString()));
                        }

                        break;
                    }
                case SoundOp sound:
                    plan.Sounds.Add(sound.Name);
                    break;
                case TutorialUiOp or VoiceOp or RadarOp or RemoveRadarOp:
                    plan.ClientFx.Add(op);
                    break;
                case StartTimerOp or CancelTimerOp:
                    plan.Timers.Add(op);
                    break;
                case SetOtherVarOp other:
                    plan.OtherVars.Add(other);
                    break;
                case NpcDropOp npcDrop:
                    plan.NpcDrops.Add(npcDrop);
                    break;
                case SpawnNpcOp { X: int sx, Y: int sy, Z: int sz } fixedSpawn:
                    plan.SpawnsAt.Add(new QuestSpawnPoint(fixedSpawn.NpcId, sx, sy, sz));
                    break;
                case SpawnNpcOp spawn:
                    plan.Spawns.Add(spawn.NpcId);
                    break;
                case SetNobleOp:
                    plan.Noble = true;
                    break;
                case TeleportOp tp:
                    plan.Teleport = (tp.X, tp.Y, tp.Z);
                    break;
                case SocialOp social:
                    plan.Social = social.Action;
                    break;
                case SummonOp summon:
                    plan.Extras.Summons.Add(summon.Summon with { QuestId = quest.Id });
                    break;
                case SayOp say:
                    plan.Extras.Says.Add(say.Text);
                    break;
                case ChangeClassOp change:
                    plan.Extras.ClassChange = change.ClassId;
                    break;
                case DespawnOp:
                    plan.Extras.Despawn = true;
                    break;
                case CastSkillOp cast:
                    plan.Extras.Casts.Add(cast);
                    break;
                case PickRandomOp pick:
                    {
                        var pool = (plan.Vars.GetValueOrDefault(pick.Pool) ?? "")
                            .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                        if (pool.Count == 0)
                        {
                            plan.Vars.Remove(pick.Target);
                            break;
                        }

                        int index = Math.Min(pool.Count - 1, (int)(roll() * pool.Count));
                        plan.Vars[pick.Target] = pool[index];
                        pool.RemoveAt(index);
                        plan.Vars[pick.Pool] = string.Join(' ', pool);
                        break;
                    }
                case RememberItemOp remember:
                    {
                        var held = inventory.Items.FirstOrDefault(i =>
                            remember.Items.Contains(i.ItemId) && i.EnchantLevel >= remember.MinEnchant);
                        if (held == null)
                        {
                            failure = Fail(QuestFailure.Item, "You do not have the required item.", quest.Id, "");
                            return false;
                        }

                        plan.Vars[remember.Key] = held.ObjectId.ToString();
                        break;
                    }
                case ExchangeVarItemOp swap:
                    {
                        int oid = plan.Vars.TryGetValue(swap.Key, out var rawOid) && int.TryParse(rawOid, out int parsedOid) ? parsedOid : 0;
                        if (inventory.Find(oid) is not { } held || !swap.Items.Contains(held.ItemId))
                        {
                            failure = Fail(QuestFailure.Item, "You do not have the required item.", quest.Id, "");
                            return false;
                        }

                        plan.Exchanges.Add((oid, held.ItemId + swap.Offset));
                        break;
                    }
            }
        }

        return true;
    }

    QuestOutcome Commit(QuestJournal journal, PlayerInventory inventory, QuestDefinition quest, Plan plan, string hook, string evt)
    {
        int condBefore = journal.Find(quest.Id) is { Phase: QuestPhase.Started } was ? was.Cond : 0;
        bool changed = WriteJournal(journal, quest.Id, plan);
        foreach (var other in plan.OtherVars)
        {
            // The step gated on this row (requiresQuest); a missing or finished row here is a broken datapack.
            var row = journal.Find(other.QuestId);
            if (row == null || row.Phase == QuestPhase.Completed)
                throw new InvalidOperationException(
                    $"Quest {quest.Id} writes var '{other.Key}' into quest {other.QuestId}, which has no open row.");
            if (row.Get(other.Key) != other.Value)
            {
                row.Set(other.Key, other.Value);
                changed = true;
            }
        }

        int condAfter = journal.Find(quest.Id) is { Phase: QuestPhase.Started } now ? now.Cond : 0;
        int[] condSet = !quest.Hidden && condAfter > 0 && condAfter != condBefore ? [quest.Id] : [];
        var touches = new List<BagTouch>();
        foreach (var (objectId, newItemId) in plan.Exchanges)
        {
            if (inventory.Find(objectId) is not { } old)
                continue;
            int enchant = old.EnchantLevel;
            inventory.Remove(old);
            touches.Add(new BagTouch(BagTouchKind.Remove, old));
            foreach (var piece in inventory.AddPieces(newItemId, 1, enchant))
                touches.Add(new BagTouch(BagTouchKind.Add, piece));
        }

        foreach (int itemId in plan.Delta.Keys.Order())
        {
            int delta = plan.Delta[itemId];
            if (delta > 0)
            {
                // A stack merge keeps the held objectId: the client needs Modify, not Add (same rule as pickup, 2ef5c42).
                var before = new HashSet<int>(inventory.Items.Select(i => i.ObjectId));
                foreach (var piece in inventory.AddPieces(itemId, delta))
                    touches.Add(new BagTouch(before.Contains(piece.ObjectId) ? BagTouchKind.Modify : BagTouchKind.Add, piece));
            }
            else if (delta < 0)
            {
                if (!inventory.TryTake(itemId, -delta, touches))
                    throw new InvalidOperationException($"Quest {quest.Id} removed item {itemId} that was no longer in the bag.");
            }
        }

        return new QuestOutcome
        {
            Html = "",
            QuestId = quest.Id,
            Hook = hook,
            Event = evt,
            JournalChanged = changed,
            CondSet = condSet,
            Sounds = plan.Sounds,
            Lines = plan.Lines,
            Items = touches,
            Exp = plan.Exp,
            Sp = plan.Sp,
            Spawns = plan.Spawns,
            SpawnsAt = plan.SpawnsAt,
            Noble = plan.Noble,
            Teleport = plan.Teleport,
            Social = plan.Social,
            Extras = plan.Extras.Empty ? QuestExtras.None : plan.Extras,
            ClientFx = plan.ClientFx,
            Timers = plan.Timers.Select(op => new QuestTimerChange(quest.Id, op)).ToArray(),
            NpcDrops = plan.NpcDrops,
            Hidden = quest.Hidden
        };
    }
}

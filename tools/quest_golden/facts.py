"""Extracts the structural facts of one Mobius quest script (ids, gates, item op constants).

Only identifiers and constant numbers are read. No Mobius source text is copied into the repo.
"""
from __future__ import annotations

import os
import re

from .javalex import Unsupported
from . import javaparse


import glob


def page_links(folder: str) -> dict[str, list[str]]:
    """Dialog page -> the ``bypass -h Quest <Script> <event>`` targets it offers.

    This is the click graph the original client shows, so a scenario can follow the pages the player
    would actually see instead of guessing which page to open.
    """
    out: dict[str, list[str]] = {}
    pattern = re.compile(r"bypass\s+-h\s+Quest\s+\S+\s+([A-Za-z0-9_\-.]+)")
    for path in sorted(glob.glob(os.path.join(folder, "*.htm*"))):
        name = os.path.basename(path)
        text = open(path, encoding="utf-8", errors="replace").read()
        seen: list[str] = []
        for m in pattern.finditer(text):
            target = m.group(1)
            if target not in seen:
                seen.append(target)
        if seen:
            out[name] = seen
    return out


class QuestFacts:
    def __init__(self, quest_id: int, folder: str, unit: dict):
        self.quest_id = quest_id
        self.folder = folder
        self.unit = unit
        cls = unit["class"]
        self.cls_name = cls["name"]
        self.extends = cls["extends"]
        self.consts: dict[str, object] = {}
        for field in cls["fields"]:
            value = _const_value(field["init"])
            if value is not None:
                self.consts[field["name"]] = value
        # Collection constants: ``Map<Integer,Integer> MOBS = new HashMap<>()`` filled by a ``static`` block, and
        # ``List<Integer> MONUMENTS = Arrays.asList(A, B)``. Quest scripts register their targets through those
        # (``addKillId(MOBS.keySet())``, ``addTalkId(NPC_ITEMS.keySet())``), so the ids only exist once the fields
        # are materialized and the static initializer has run.
        self._materialize_collections()
        self._apply_static_init()
        self.start_npcs: set[int] = set()
        self.talk_npcs: set[int] = set()
        self.kill_npcs: set[int] = set()
        self.attack_npcs: set[int] = set()
        self.first_talk_npcs: set[int] = set()
        self.quest_items: set[int] = set()
        self.min_level = 0
        self.links = page_links(folder)
        # Mobius caps some grants by count instead of by a giveItemRandomly limit: ``if (getQuestItemsCount(x) < N)``
        # around a plain ``giveItems``. That N is the same "kill until the counter fills" rule, so it is read from
        # whichever guard the script actually uses.
        self.item_caps: dict[int, int] = _item_caps(unit, self.consts)
        self._read_constructor()

    # ---- constants ------------------------------------------------------------------------
    def _materialize_collections(self) -> None:
        """Turns ``new HashMap<>()`` / ``Arrays.asList(...)`` constants into live containers.

        ``Map<Integer,Integer> MOBS = new HashMap<>()`` has no ids in its initializer; they arrive in the ``static``
        block (``MOBS.put(20385, ORC_AMULET)``). A list constant (``Arrays.asList(A, B, C)``) is folded here too.
        """
        for field in self.unit["class"]["fields"]:
            name = field["name"]
            init = field["init"]
            if init is None:
                continue
            if init[0] == "new" and init[1] in ("HashMap", "TreeMap", "LinkedHashMap", "Hashtable"):
                self.consts[name] = {}
            elif init[0] == "new" and init[1] in ("ArrayList", "LinkedList", "HashSet", "TreeSet"):
                self.consts[name] = []
            elif init[0] == "call" and init[1] == ("name", "Arrays") and init[2] == "asList":
                values = [self.resolve(a) for a in init[3]]
                self.consts[name] = [v for v in values if v is not None]

    def _apply_static_init(self) -> None:
        for body in self.unit["class"]["inits"]:
            for stmt in body:
                if stmt[0] != "expr" or stmt[1][0] != "call":
                    continue
                _, target, name, arg_nodes = stmt[1]
                if target is None or target[0] != "name":
                    continue
                container = self.consts.get(target[1])
                args = [self.resolve(a) for a in arg_nodes]
                if isinstance(container, dict) and name == "put" and len(args) == 2:
                    # The key is the registered id (npc / monster); the value is the item or amount the script
                    # reads back later, and it may be an ItemHolder this resolver keeps as a tuple.
                    if isinstance(args[0], int):
                        container[args[0]] = args[1]
                elif isinstance(container, list) and name in ("add", "addAll") and args:
                    for value in args:
                        if isinstance(value, int):
                            container.append(value)
                        elif isinstance(value, list):
                            container.extend(v for v in value if isinstance(v, int))

    # ---- constructor registrations -------------------------------------------------------
    def _read_constructor(self) -> None:
        ctor = next((m for m in self.unit["class"]["methods"] if m.get("ctor")), None)
        if ctor is None:
            return
        for stmt in ctor["body"][1]:
            if stmt[0] != "expr" or stmt[1][0] != "call":
                continue
            _, target, name, arg_nodes = stmt[1]
            if target is not None:
                continue
            args = [self.resolve(a) for a in arg_nodes]
            flat = _numbers(args)
            if name == "addStartNpc":
                self.start_npcs |= {int(a) for a in flat if isinstance(a, int)}
            elif name == "addTalkId":
                self.talk_npcs |= {int(a) for a in flat if isinstance(a, int)}
            elif name in ("addKillId", "addAttackId"):
                target_set = self.kill_npcs if name == "addKillId" else self.attack_npcs
                target_set |= {int(a) for a in flat if isinstance(a, int)}
                if name == "addKillId":
                    self.kill_npcs |= self.attack_npcs
            elif name == "addFirstTalkId":
                self.first_talk_npcs |= {int(a) for a in flat if isinstance(a, int)}
            elif name == "registerQuestItems":
                self.quest_items |= {int(a) for a in flat if isinstance(a, int)}

    def resolve(self, node):
        """Constant-fold one argument: a literal, a constant name, an ``ItemHolder`` field, or an array of them."""
        if node is None:
            return None
        kind = node[0]
        if kind == "lit":
            return node[1]
        if kind == "name":
            value = self.consts.get(node[1])
            if isinstance(value, (list, dict)):
                # A whole collection used as an argument (``addTalkId(NPC_ITEMS)`` is malformed, but
                # ``Arrays.asList(...)`` constants are handed to helpers this way).
                return list(value) if isinstance(value, list) else list(value.keys())
            if isinstance(value, tuple) and value and value[0] == "new":
                # ``ItemHolder`` constant: (new, ItemHolder, [itemId, count]).
                args = value[2] if len(value) > 2 else []
                return int(args[0]) if args and isinstance(args[0], int) else None
            return value
        if kind == "call" and node[1] is not None and node[1][0] == "name":
            holder = self.consts.get(node[1][1])
            if isinstance(holder, dict) and node[2] in ("keySet", "values", "entrySet"):
                # ``addKillId(MOBS.keySet())``: the ids live in the map, the values are item ids.
                return list(holder.keys()) if node[2] != "values" else list(holder.values())
            if isinstance(holder, list) and node[2] in ("size", "iterator", "stream"):
                return len(holder) if node[2] == "size" else list(holder)
            if isinstance(holder, tuple) and holder and holder[0] == "new":
                # ``MEDICINAL_HERB.getId()`` / ``.getCount()`` on an ItemHolder constant.
                args = holder[2] if len(holder) > 2 else []
                if node[2] == "getId" and args:
                    return args[0]
                if node[2] == "getCount":
                    return args[1] if len(args) > 1 else 1
            return None
        if kind == "array":
            return [self.resolve(item) for item in node[1]]
        if kind == "field":
            return self.resolve(node[1])
        return None


def _item_caps(unit: dict, consts: dict[str, object]) -> dict[int, int]:
    """Item id -> the count a Mobius script stops granting it at.

    Covers both spellings the pinned tree uses:

    * ``giveItemRandomly(player, npc, ITEM, 1, LIMIT, chance, ...)`` — the limit argument;
    * ``if (getQuestItemsCount(player, ITEM) < LIMIT) { ... giveItems(player, ITEM, 1); ... }`` — a count guard
      around a plain grant (Q157's 20 adamantite ore, Q42's 30 map pieces).

    A repeat fold in the scenario builder needs this: only a capped counter is something the player has to grind to
    a number, and an uncapped reward must stay one kill per step instead of an arbitrary pile.
    """
    caps: dict[int, int] = {}

    def resolve(node):
        if node is None:
            return None
        if node[0] == "lit":
            return node[1]
        if node[0] == "name":
            value = consts.get(node[1])
            if isinstance(value, tuple) and value and value[0] == "new":
                args = value[2] if len(value) > 2 else []
                return int(args[0]) if args and isinstance(args[0], int) else None
            return value
        if node[0] == "call" and node[1] is not None and node[1][0] == "name":
            holder = consts.get(node[1][1])
            if isinstance(holder, tuple) and holder and holder[0] == "new":
                args = holder[2] if len(holder) > 2 else []
                if node[2] == "getId" and args:
                    return args[0]
                if node[2] == "getCount":
                    return args[1] if len(args) > 1 else 1
        return None

    def count_guards(condition) -> dict[int, int]:
        """``getQuestItemsCount(x) < N`` (and ``<=`` / reversed) -> ``{x: N}`` — the count the grant stops below.

        The guard is usually one leg of an ``&&`` chain (``qs.isCond(1) && getRandom(10) < 4 &&
        getQuestItemsCount(ORE) < 20``), so the whole conjunction is searched, not just the top node.
        """
        out: dict[int, int] = {}
        if not isinstance(condition, tuple):
            return out
        if condition[0] == "binary" and condition[1] in ("&&", "||"):
            out.update(count_guards(condition[2]))
            out.update(count_guards(condition[3]))
            return out
        if condition[0] != "binary":
            return out
        op = condition[1]
        if op == "==":
            # ``getQuestItemsCount(x) == N`` inside the grant block: the counter tops out at N either way.
            for call_node, bound_node in ((condition[2], condition[3]), (condition[3], condition[2])):
                if not isinstance(call_node, tuple) or call_node[0] != "call":
                    continue
                if call_node[2] != "getQuestItemsCount":
                    continue
                args = [resolve(a) for a in call_node[3]]
                bound = resolve(bound_node)
                item_id = next((a for a in args if isinstance(a, int) and not isinstance(a, bool)), None)
                if item_id is not None and isinstance(bound, int) and not isinstance(bound, bool) and bound > 0:
                    out[int(item_id)] = int(bound)
            return out
        for call_node, bound_node in ((condition[2], condition[3]), (condition[3], condition[2])):
            if not isinstance(call_node, tuple) or call_node[0] != "call":
                continue
            if call_node[2] != "getQuestItemsCount":
                continue
            args = [resolve(a) for a in call_node[3]]
            bound = resolve(bound_node)
            item_id = next((a for a in args if isinstance(a, int) and not isinstance(a, bool)), None)
            if item_id is None or not isinstance(bound, int) or isinstance(bound, bool):
                continue
            if call_node is condition[2]:
                limit = {"<": bound, "<=": bound + 1}.get(op)
            else:
                limit = {">": bound, ">=": bound + 1}.get(op)
            if limit is not None and limit > 0:
                out[int(item_id)] = int(limit)
        return out

    def walk(node, active: dict[int, int]) -> None:
        if isinstance(node, tuple):
            if node and node[0] == "if":
                local = dict(active)
                local.update(count_guards(node[1]))
                # A count guard is itself the cap signal: ``getQuestItemsCount(x) == 30`` next to the grant is the
                # counter's top (Q42's 30 map pieces), whether or not the grant sits inside that same branch.
                for item_id, limit in local.items():
                    caps[item_id] = max(caps.get(item_id, 0), limit)
                # The condition is walked too: a grant can sit in the test itself, as Mobius writes
                # ``if (qs != null && giveItemRandomly(...)) { qs.setCond(4); }`` (Q32).
                walk(node[1], local)
                walk(node[2], local)
                if len(node) > 3:
                    walk(node[3], local)
                return
            if node and node[0] == "call" and node[2] == "giveItemRandomly":
                args = [resolve(a) for a in node[3]]
                nums = [a for a in args if isinstance(a, int) and not isinstance(a, bool)]
                # After the player and npc objects are dropped the arities are
                # (item, amount, limit, chance) or (item, min, max, limit, chance).
                if len(nums) == 4:
                    item_id, limit = nums[0], nums[2]
                elif len(nums) == 5:
                    item_id, limit = nums[0], nums[3]
                else:
                    item_id = limit = None
                if isinstance(item_id, int) and isinstance(limit, int) and limit > 0:
                    caps[int(item_id)] = max(caps.get(int(item_id), 0), int(limit))
            if node and node[0] == "call" and node[2] in ("giveItems", "giveItemsOrDrop"):
                nums = [resolve(a) for a in node[3]]
                nums = [n for n in nums if isinstance(n, int) and not isinstance(n, bool)]
                if nums:
                    item_id = int(nums[0])
                    if active.get(item_id, 0) > 0:
                        caps[item_id] = max(caps.get(item_id, 0), active[item_id])
            for item in node:
                walk(item, active)
        elif isinstance(node, list):
            for item in node:
                walk(item, active)

    for method in unit["class"]["methods"]:
        walk(method["body"], {})
    return caps


def _const_value(node):
    if node is None:
        return None
    if node[0] == "lit":
        return node[1]
    if node[0] == "new":
        # ``new ItemHolder(itemId, count)`` / ``new ItemHolder(itemId)``: keep the arguments so a field can be
        # resolved to its item id and count (``MEDICINAL_HERB.getId()``, ``MEDICINAL_HERB.getCount()``).
        return ("new", node[1][1] if isinstance(node[1], tuple) else node[1], [item[1] for item in node[2]
                                                                           if isinstance(item, tuple) and item[0] == "lit"])
    if node[0] == "array":
        return [item[1] for item in node[1] if item[0] == "lit"]
    return None


def _numbers(values) -> list[int]:
    """Flattens resolved constructor arguments: ``addKillId(MOBS)`` with ``int[] MOBS`` yields every id."""
    out: list[int] = []

    def walk(value):
        if isinstance(value, bool):
            return
        if isinstance(value, int):
            out.append(value)
        elif isinstance(value, (list, tuple)):
            for item in value:
                walk(item)

    for value in values:
        walk(value)
    return out


def load(path: str) -> QuestFacts:
    quest_id = int(re.match(r"Q0*(\d{5})_", os.path.basename(path)).group(1))
    unit = javaparse.parse(open(path, encoding="utf-8", errors="replace").read())
    return QuestFacts(quest_id, os.path.dirname(path), unit)


def find_scripts(root: str) -> dict[int, str]:
    """quest id -> java path for every ``Qxxxxx_Name/Qxxxxx_Name.java`` under a Mobius quest root."""
    out: dict[int, str] = {}
    for entry in sorted(os.listdir(root)):
        m = re.match(r"Q0*(\d{5})_", entry)
        if not m:
            continue
        path = os.path.join(root, entry, entry + ".java")
        if os.path.exists(path):
            out[int(m.group(1))] = path
    return out

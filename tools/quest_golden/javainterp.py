"""An independent executor for the Mobius CT_0 quest scripts.

The model implements the slice of the Mobius quest API the scripts call (QuestState transitions,
inventory helpers, race/level/class gates, deterministic randomness) and executes the parsed Java.
It never consults Fineage: the answers in an emitted golden are the Mobius answers.

Randomness is two-valued by design. A scenario runs with ``always`` (every draw returns 0, so every
chance gate passes) or ``never`` (every draw returns just under 1, so every chance gate fails).
Scripts whose draws are not chance gates (a random index, a random amount, a card shuffle) are
refused, because a two-point probe cannot pin them down.
"""
from __future__ import annotations

from .javalex import Unsupported


class Refuse(Unsupported):
    """The script needs behaviour the model does not implement (reported as ``no-golden``)."""


class Break(Exception):
    def __init__(self, kind: str):
        self.kind = kind


class Return(Exception):
    def __init__(self, value):
        self.value = value


# Mobius Race enum ordinals relevant to quests (org.l2jmobius.gameserver.enums.Race).
RACE = {"HUMAN": 0, "ELF": 1, "DARK_ELF": 2, "ORC": 3, "DWARF": 4}

# Enums whose constants are allowed to be referenced as ``Enum.NAME``.
STATIC_OWNERS = {"Rnd", "Math", "Integer", "Long", "Double", "Byte", "Short", "Boolean", "String",
                 "Integer.valueOf", "Objects", "Collections", "Arrays", "Util", "Config"}
ENUM_OWNERS = {"Race", "State", "QuestType", "QuestSound", "NpcStringId", "ChatType", "SocialAction",
               "Inventory", "ItemType", "SkillType"}

# Server configuration the interlude scripts read. These are the defaults of the pinned Mobius CT0
# ``Config.java`` (the values a stock Interlude server runs with), read from the source once here so a script
# multiplying a chance by ``Config.RATE_QUEST_DROP`` folds to the same number the server would compute. A
# non-default rate is a server-owner setting, not a quest rule, so the golden pins the stock value.
CONFIG_DEFAULTS = {
    "RATE_QUEST_DROP": 1.0,
    "RATE_QUEST_REWARD": 1.0,
    "ALT_PARTY_RANGE": 1500,
    "ALT_PARTY_RANGE2": 1500,
    "DISABLE_TUTORIAL": False,
    "RAID_MIN_RESPAWN_MULTIPLIER": 1.0,
    "RAID_MAX_RESPAWN_MULTIPLIER": 1.0,
}

# State constants of org.l2jmobius.gameserver.model.quest.State.
CREATED, STARTED, COMPLETED = 0, 1, 2


class QuestStateModel:
    """Mobius ``QuestState``: created/started/completed, cond, memo and free vars."""

    def __init__(self, journal: "Journal", quest_id: int, state: int = CREATED, present: bool = False):
        self.journal = journal
        self.quest_id = quest_id
        self.state = state
        self.present = present
        self.vars: dict[str, str] = {}

    @property
    def cond(self) -> int:
        if self.state != STARTED:
            return 0
        return _as_int(self.vars.get("cond", "0"))

    def is_started(self) -> bool:
        return self.state == STARTED

    def is_created(self) -> bool:
        return self.state == CREATED

    def is_completed(self) -> bool:
        return self.state == COMPLETED

    def start_quest(self) -> None:
        if self.state == CREATED:
            self.vars["cond"] = "1"
            self.state = STARTED
            self.present = True

    def set_cond(self, value) -> None:
        if self.state != STARTED:
            return
        self.vars["cond"] = str(int(value))

    def set(self, key: str, value) -> None:
        if value is None:
            value = ""
        self.vars[key] = str(value)
        if key == "cond":
            pass

    def get(self, key: str):
        return self.vars.get(key)

    def get_int(self, key: str) -> int:
        return _as_int(self.vars.get(key) or "0")

    def is_set(self, key: str) -> bool:
        return key in self.vars

    def unset(self, key: str) -> None:
        self.vars.pop(key, None)

    def set_memo(self, value) -> None:
        self.vars["memoState"] = str(int(value))

    def get_memo(self) -> int:
        return _as_int(self.vars.get("memoState") or "0") if self.state == STARTED else 0

    def set_memo_ex(self, slot, value) -> None:
        self.vars[f"memoStateEx{int(slot)}"] = str(int(value))

    def get_memo_ex(self, slot) -> int:
        return _as_int(self.vars.get(f"memoStateEx{int(slot)}") or "0")

    def exit_quest(self, repeatable: bool) -> None:
        if self.state != STARTED:
            return
        self.journal.wipe_quest_items(self.quest_id)
        if repeatable:
            self.journal.remove(self.quest_id)
        else:
            self.state = COMPLETED
            self.present = True
        self.vars.clear()

    def clone(self) -> "QuestStateModel":
        other = QuestStateModel(self.journal, self.quest_id, self.state, self.present)
        other.vars = dict(self.vars)
        return other

    def key(self) -> tuple:
        return (self.state, self.present, tuple(sorted(self.vars.items())))


def _as_int(text: str) -> int:
    try:
        return int(text)
    except (TypeError, ValueError):
        return 0


def _quest_id_of(script_name: str):
    """``Q00017_LightAndDarkness`` / ``Q17`` -> 17; anything else is not a quest class."""
    import re as _re
    match = _re.fullmatch(r"Q(\d{1,5})(?:_.*)?", script_name)
    return int(match.group(1)) if match else None


class Journal:
    """The character's quest rows and bag, driven by Mobius semantics."""

    def __init__(self, quest_items: dict[int, list[int]], item_caps: dict[int, int] | None = None):
        self.rows: dict[int, QuestStateModel] = {}
        self.items: dict[int, int] = {}
        # Items the Mobius script caps while granting them (``giveItemRandomly(..., limit, ...)`` or a
        # ``getQuestItemsCount(item) < N`` guard around a plain ``giveItems``). A repeat fold — "kill until the
        # counter fills", 30 map pieces — is only built from these: an item with no cap in the script is a real
        # per-kill reward, but repeating the kill forever is not a step the player has to take.
        self.item_caps: dict[int, int] = dict(item_caps or {})
        self.capped_drops: set[int] = set()
        self.adena = 0
        self.exp = 0
        self.sp = 0
        self._quest_items = quest_items
        self.spawns: list[int] = []
        self.teleports: list[tuple[int, int, int]] = []
        self.social = 0
        self.noble = False
        self.class_change = None

    def row(self, quest_id: int, create: bool) -> QuestStateModel | None:
        row = self.rows.get(quest_id)
        if row is None and create:
            row = QuestStateModel(self, quest_id, CREATED, present=True)
            self.rows[quest_id] = row
        return row

    def remove(self, quest_id: int) -> None:
        self.rows.pop(quest_id, None)

    def quest_items_for(self, quest_id: int) -> set[int]:
        return set(self._quest_items.get(quest_id, []))

    def wipe_quest_items(self, quest_id: int) -> None:
        for item_id in self._quest_items.get(quest_id, []):
            self.items.pop(item_id, None)

    def add_item(self, item_id: int, count: int) -> None:
        if count <= 0:
            return
        if item_id == 57:
            self.adena += count
            return
        self.items[item_id] = self.items.get(item_id, 0) + count

    def take_item(self, item_id: int, count: int) -> int:
        held = self.items.get(item_id, 0)
        taken = held if count < 0 else min(held, count)
        if taken < held:
            self.items[item_id] = held - taken
        else:
            self.items.pop(item_id, None)
        return taken

    def count(self, item_id: int) -> int:
        return self.adena if item_id == 57 else self.items.get(item_id, 0)

    def key(self) -> tuple:
        return (tuple(sorted((k, v) for k, v in self.items.items() if v > 0)), self.adena,
                tuple(sorted((q, r.key()) for q, r in self.rows.items())))

    def snapshot(self) -> dict:
        return {
            "items": {str(k): v for k, v in sorted(self.items.items()) if v},
            "adena": self.adena,
            "exp": self.exp,
            "sp": self.sp,
            "rows": {
                str(q): {"state": r.state, "cond": r.cond, "vars": dict(sorted(r.vars.items()))}
                for q, r in sorted(self.rows.items())
            },
        }

    def clone(self) -> "Journal":
        other = Journal(self._quest_items, self.item_caps)
        other.rows = {q: r.clone() for q, r in self.rows.items()}
        for row in other.rows.values():
            row.journal = other
        other.items = dict(self.items)
        other.item_caps = dict(self.item_caps)
        other.capped_drops = set(self.capped_drops)
        other.adena, other.exp, other.sp = self.adena, self.exp, self.sp
        other.spawns = list(self.spawns)
        other.teleports = list(self.teleports)
        other.social = self.social
        other.noble = self.noble
        other.class_change = self.class_change
        return other


class Player:
    def __init__(self, race: int, level: int, class_id: int, name: str = "Tester", object_id: int = 268500001):
        self.race = race
        self.level = level
        self.class_id = class_id
        self.name = name
        self.object_id = object_id
        self.in_party = False
        self.sub_class = False

    def is_mage_class(self) -> bool:
        return self.class_id in MAGE_CLASSES


MAGE_CLASSES = {
    10, 11, 12, 13, 14, 15, 16, 17, 25, 26, 27, 28, 29, 30, 38, 39, 40, 41, 42, 43, 49, 50, 51, 52,
    94, 95, 96, 97, 98, 103, 104, 105, 110, 111, 112, 115, 116,
}


class Npc:
    def __init__(self, npc_id: int):
        self.npc_id = npc_id

    def get_id(self) -> int:
        return self.npc_id


class Cond:
    """A boolean result that still knows the quest row it came from (for Mobius truthiness)."""

    __slots__ = ("value",)

    def __init__(self, value):
        self.value = value

    def __bool__(self):
        return bool(self.value)


class Draw:
    """An unresolved ``getRandom(bound)`` draw.

    Mobius spells the same chance both ways round: a 20% drop is ``getRandom(10) < 2`` in one script and
    ``getRandom(10) > 7`` in another. A probe that only ever returns the range's low end makes every top-tail gate
    impossible, and one that only returns the high end makes every bottom-tail gate impossible, so the draw is
    kept symbolic until the comparison it sits in decides which end of the range it has to come from. The
    comparison is what carries the probability; the raw number only matters to the gate.
    """

    __slots__ = ("bound",)

    def __init__(self, bound: int):
        self.bound = max(1, int(bound))

    def __repr__(self):
        return f"Draw({self.bound})"


class Interp:
    """Evaluates the parsed quest class against the model."""

    def __init__(self, unit: dict, quest_id: int, journal: Journal, player: Player, always: bool = True):
        self.cls = unit["class"]
        self.quest_id = quest_id
        self.journal = journal
        self.player = player
        self.always = always
        self.draws = 0
        self.consts: dict[str, object] = {}
        self.methods = {m["name"]: m for m in self.cls["methods"] if not m.get("ctor")}
        self.overloads: dict[str, list[dict]] = {}
        for m in self.cls["methods"]:
            if not m.get("ctor"):
                self.overloads.setdefault(m["name"], []).append(m)
        self.ctor = next((m for m in self.cls["methods"] if m.get("ctor")), None)
        self.globals: dict[str, object] = {}
        self._load_fields()

    # ---- static data ---------------------------------------------------------------------
    def _load_fields(self) -> None:
        for field in self.cls["fields"]:
            self.consts[field["name"]] = self.eval_const(field["init"])
        for body in self.cls["inits"]:
            self.run_block(body, {})

    def eval_const(self, node, scope: dict | None = None):
        """Evaluates a constant-foldable node. ``scope`` is the live frame: a ``new`` argument can be a parameter
        (``new NpcSay(npc, ChatType.GENERAL, ...)`` inside ``onKill``), so the arguments are evaluated against the
        frame rather than against the static field table only.
        """
        if node is None:
            return None
        if node[0] == "array":
            return [self.eval_const(item, scope) for item in node[1]]
        if node[0] == "new":
            typ, args = node[1], node[2]
            if typ in ("HashMap", "TreeMap", "LinkedHashMap"):
                return {}
            if typ in ("ArrayList", "LinkedList", "HashSet", "TreeSet"):
                return []
            return ("new", typ, [self.eval_const(a, scope) for a in args])
        return self.eval(node, scope or {})

    # ---- entry points --------------------------------------------------------------------
    def on_adv_event(self, event: str, npc: Npc):
        return self.invoke("onAdvEvent", [event, npc, self.player])

    def on_talk(self, npc: Npc):
        return self.invoke("onTalk", [npc, self.player])

    def on_kill(self, npc: Npc):
        return self.invoke("onKill", [npc, self.player, False])

    def on_attack(self, npc: Npc):
        return self.invoke("onAttack", [npc, self.player, False])

    def on_first_talk(self, npc: Npc):
        return self.invoke("onFirstTalk", [npc, self.player])

    def invoke(self, name: str, args: list):
        method = self.methods.get(name)
        if method is None:
            raise Refuse(f"{name} not implemented by the script")
        return self.invoke_decl(name, method, args)

    def invoke_decl(self, name: str, method: dict, args: list):
        if len(args) < len(method["params"]):
            args = args + [None] * (len(method["params"]) - len(args))
        scope: dict[str, object] = {}
        for (typ, pname), value in zip(method["params"], args):
            scope[pname] = value
        try:
            self.run_block(method["body"][1], scope)
        except Return as ret:
            return ret.value
        return None

    # ---- statements ----------------------------------------------------------------------
    def run_block(self, stmts: list, scope: dict) -> None:
        for stmt in stmts:
            self.run_stmt(stmt, scope)

    def run_stmt(self, node, scope: dict) -> None:
        kind = node[0]
        if kind == "block":
            self.run_block(node[1], scope)
        elif kind == "empty":
            return
        elif kind == "expr":
            self.eval(node[1], scope)
        elif kind == "decl":
            for name, dims, init in node[2]:
                scope[name] = self.eval(init, scope) if init is not None else None
        elif kind == "if":
            if self.truth(self.eval(node[1], scope)):
                self.run_stmt(node[2], scope)
            elif node[3] is not None:
                self.run_stmt(node[3], scope)
        elif kind == "return":
            raise Return(self.eval(node[1], scope) if node[1] is not None else None)
        elif kind == "break":
            raise Break("break")
        elif kind == "continue":
            raise Break("continue")
        elif kind == "switch":
            self.run_switch(node, scope)
        elif kind == "while":
            guard = 0
            while self.truth(self.eval(node[1], scope)):
                guard += 1
                if guard > 1000:
                    raise Refuse("loop did not terminate in 1000 iterations")
                try:
                    self.run_stmt(node[2], scope)
                except Break as brk:
                    if brk.kind == "break":
                        break
        elif kind == "do":
            guard = 0
            while True:
                guard += 1
                if guard > 1000:
                    raise Refuse("loop did not terminate in 1000 iterations")
                try:
                    self.run_stmt(node[1], scope)
                except Break as brk:
                    if brk.kind == "break":
                        break
                if not self.truth(self.eval(node[2], scope)):
                    break
        elif kind == "for":
            self.run_stmt(node[1], scope)
            guard = 0
            while node[2] is None or self.truth(self.eval(node[2], scope)):
                guard += 1
                if guard > 1000:
                    raise Refuse("loop did not terminate in 1000 iterations")
                try:
                    self.run_stmt(node[4], scope)
                except Break as brk:
                    if brk.kind == "break":
                        break
                if node[3] is not None:
                    self.eval(node[3], scope)
        elif kind == "foreach":
            _, _typ, name, iterable, body = node
            for value in self.iterate(self.eval(iterable, scope)):
                scope[name] = value
                try:
                    self.run_stmt(body, scope)
                except Break as brk:
                    if brk.kind == "break":
                        break
        else:
            raise Refuse(f"statement {kind}")

    def run_switch(self, node, scope: dict) -> None:
        subject = self.eval(node[1], scope)
        matched = False
        for labels, stmts in node[2]:
            if not matched:
                for label in labels:
                    if label[0] == "default":
                        continue
                    if self.same(self.eval(label, scope), subject):
                        matched = True
                        break
            if matched:
                try:
                    for stmt in stmts:
                        self.run_stmt(stmt, scope)
                except Break as brk:
                    if brk.kind == "break":
                        return
                    raise
                return

    def iterate(self, value):
        if value is None:
            raise Refuse("iterate over null")
        if isinstance(value, dict):
            raise Refuse("iterate a map directly")
        if isinstance(value, (list, tuple)):
            return value
        raise Refuse(f"iterate over {type(value).__name__}")

    # ---- expressions ---------------------------------------------------------------------
    def eval(self, node, scope: dict):
        kind = node[0]
        if kind == "lit":
            return node[1]
        if kind == "name":
            return self.name(node[1], scope)
        if kind == "this":
            return ("this",)
        if kind == "field":
            return self.field(node[1], node[2], scope)
        if kind == "call":
            return self.call(node[1], node[2], node[3], scope)
        if kind == "binary":
            return self.binary(node[1], node[2], node[3], scope)
        if kind == "unary":
            return self.unary(node[1], node[2], scope)
        if kind == "cond":
            return self.eval(node[2], scope) if self.truth(self.eval(node[1], scope)) else self.eval(node[3], scope)
        if kind == "assign":
            return self.assign(node[1], node[2], node[3], scope)
        if kind == "index":
            target = self.eval(node[1], scope)
            index = self.eval(node[2], scope)
            if isinstance(index, Draw):
                raise Refuse("random value used as an index")
            if isinstance(target, dict):
                return target.get(index)
            if isinstance(target, (list, tuple)):
                return target[int(index)]
            raise Refuse("index into a non-container")
        if kind == "super":
            return self.super_call(node[1], node[2], scope)
        if kind == "new":
            return self.eval_const(node, scope)
        if kind == "newarray":
            return []
        if kind == "array":
            return [self.eval(item, scope) for item in node[1]]
        if kind == "classlit":
            return node[1][1]
        if kind == "postfix":
            current = self.eval(node[2], scope)
            return current + 1 if node[1] == "++" else current - 1
        raise Refuse(f"expression {kind}")

    def name(self, raw: str, scope: dict):
        if raw in scope:
            return scope[raw]
        if raw in self.consts:
            return self.consts[raw]
        if raw in RACE:
            return RACE[raw]
        if raw in ("CREATED", "STARTED", "COMPLETED"):
            return {"CREATED": CREATED, "STARTED": STARTED, "COMPLETED": COMPLETED}[raw]
        if raw in ENUM_OWNERS:
            return ("enum", raw)
        if raw in STATIC_OWNERS:
            return raw
        raise Refuse(f"unbound name {raw}")

    def field(self, target_node, field_name: str, scope: dict):
        target = self.eval(target_node, scope)
        if field_name == "CREATED":
            return CREATED
        if field_name == "STARTED":
            return STARTED
        if field_name == "COMPLETED":
            return COMPLETED
        if isinstance(target, tuple) and target and target[0] == "this":
            if field_name in self.consts:
                return self.consts[field_name]
        if isinstance(target, tuple) and target and target[0] == "enum":
            if target[1] == "Race" and field_name in RACE:
                return RACE[field_name]
            if target[1] in ("State", "QuestType") and field_name in ("CREATED", "STARTED", "COMPLETED"):
                return {"CREATED": CREATED, "STARTED": STARTED, "COMPLETED": COMPLETED}[field_name]
            if target[1] in ("Inventory",) and field_name == "ADENA_ID":
                return 57
            # An enum constant that only rides along in a packet or a message: opaque to quest state.
            return ("enumconst", target[1], field_name)
        if target == "Config" and field_name in CONFIG_DEFAULTS:
            # ``Config.RATE_QUEST_DROP`` / ``Config.ALT_PARTY_RANGE``: stock CT0 server setting.
            return CONFIG_DEFAULTS[field_name]
        if field_name in ("HUMAN", "ELF", "DARK_ELF", "ORC", "DWARF"):
            return RACE[field_name]
        if isinstance(target, dict):
            return target.get(field_name)
        raise Refuse(f"field {field_name}")

    def assign(self, op: str, lhs, rhs, scope: dict):
        value = self.eval(rhs, scope)
        if op != "=":
            current = self.eval(lhs, scope)
            value = self.binary(op[:-1], ("lit", current), ("lit", value), scope)
        if lhs[0] == "name":
            scope[lhs[1]] = value
        elif lhs[0] == "index":
            target = self.eval(lhs[1], scope)
            index = self.eval(lhs[2], scope)
            if isinstance(target, dict):
                target[index] = value
            elif isinstance(target, list):
                while len(target) <= int(index):
                    target.append(None)
                target[int(index)] = value
            else:
                raise Refuse("assign into a non-container")
        elif lhs[0] == "field":
            target = self.eval(lhs[1], scope)
            if isinstance(target, dict):
                target[lhs[2]] = value
            else:
                raise Refuse("assign into a field")
        else:
            raise Refuse("assign to this lvalue")
        return value

    def truth(self, value) -> bool:
        if isinstance(value, Cond):
            return bool(value.value)
        if isinstance(value, Draw):
            raise Refuse("random value used as a condition")
        if isinstance(value, str):
            raise Refuse("string used as a condition")
        return bool(value)

    def same(self, a, b) -> bool:
        return a == b

    @staticmethod
    def _compare(op: str, a: int, b: int) -> bool:
        if op == "<":
            return a < b
        if op == ">":
            return a > b
        if op == "<=":
            return a <= b
        if op == ">=":
            return a >= b
        if op == "==":
            return a == b
        return a != b

    def _resolve_draw(self, op: str, draw: Draw, other: int) -> bool:
        """Answer a comparison against a draw the way the probe's mode requires.

        The probe is two-valued: ``always`` means "this chance came up", ``never`` means "it did not". The draw's own
        number only exists to move the comparison to one side, so the value is chosen from the range the comparison
        allows — which is what makes ``getRandom(10) > 7`` (a 20% tail) and ``getRandom(10) < 2`` (the same 20%)
        behave identically instead of one of them never firing.
        """
        bound = draw.bound
        candidates = [0, bound - 1]
        for near in (other - 1, other, other + 1):
            if 0 <= near < bound:
                candidates.append(near)
        for value in candidates:
            if self._compare(op, value, other) == self.always:
                return self.always
        # The comparison can never be satisfied either way (``getRandom(10) > 20``): not a chance gate.
        return self._compare(op, 0, other)

    def binary(self, op: str, left, right, scope: dict):
        if op == "&&":
            if not self.truth(self.eval(left, scope)):
                return False
            return self.truth(self.eval(right, scope))
        if op == "||":
            if self.truth(self.eval(left, scope)):
                return True
            return self.truth(self.eval(right, scope))
        a = self.eval(left, scope)
        b = self.eval(right, scope)
        if op in ("<", ">", "<=", ">=", "==", "!="):
            if isinstance(a, Draw) and not isinstance(b, Draw):
                return self._resolve_draw(op, a, int(b))
            if isinstance(b, Draw) and not isinstance(a, Draw):
                flipped = {"<": ">", ">": "<", "<=": ">=", ">=": "<=", "==": "==", "!=": "!="}[op]
                return self._resolve_draw(flipped, b, int(a))
            if isinstance(a, Draw) and isinstance(b, Draw):
                raise Refuse("two draws compared")
        if op == "==":
            return a == b
        if op == "!=":
            return a != b
        if isinstance(a, Cond):
            a = a.value
        if isinstance(b, Cond):
            b = b.value
        if isinstance(a, Draw) or isinstance(b, Draw):
            raise Refuse(f"draw used in {op}")
        if isinstance(a, str) or isinstance(b, str):
            if op == "+":
                return str(a) + str(b)
            raise Refuse(f"string operator {op}")
        if op == "<":
            return a < b
        if op == ">":
            return a > b
        if op == "<=":
            return a <= b
        if op == ">=":
            return a >= b
        if op == "+":
            return a + b
        if op == "-":
            return a - b
        if op == "*":
            return a * b
        if op == "/":
            return a // b if isinstance(a, int) and isinstance(b, int) else a / b
        if op == "%":
            return a % b
        if op == "&":
            return a & b
        if op == "|":
            return a | b
        if op == "^":
            return a ^ b
        if op == "<<":
            return a << b
        if op == ">>":
            return a >> b
        raise Refuse(f"operator {op}")

    def unary(self, op: str, operand, scope: dict):
        value = self.eval(operand, scope)
        if op == "!":
            return not self.truth(value)
        if op == "-":
            return -value
        if op == "+":
            return value
        if op == "~":
            return ~value
        if op == "++":
            return self.assign("=", operand, ("lit", self.eval(operand, scope) + 1), scope)
        if op == "--":
            return self.assign("=", operand, ("lit", self.eval(operand, scope) - 1), scope)
        raise Refuse(f"unary {op}")

    # ---- API surface ---------------------------------------------------------------------
    def call(self, target, name: str, arg_nodes: list, scope: dict):
        args = [self.eval(a, scope) for a in arg_nodes]
        if target is None:
            return self.static_call(name, args)
        receiver = self.eval(target, scope)
        return self.method_call(receiver, name, args)

    def static_call(self, name: str, args: list):
        handler = getattr(self, "api_" + name.replace(".", "_"), None)
        if handler is not None:
            return handler(*args)
        # A helper method the quest script itself declares (``giveItem(...)``, ``setHtml(...)``).
        if name in self.methods:
            return self.invoke_best(name, args)
        raise Refuse(f"{name}(...) outside the model")

    def invoke_best(self, name: str, args: list):
        """Pick the declaration whose fixed arity matches (Mobius quests overload helpers freely)."""
        decls = self.overloads.get(name)
        if not decls:
            return self.invoke(name, args)
        for decl in decls:
            if len(args) == len(decl["params"]) or len(decl["params"]) == 0:
                return self.invoke_decl(name, decl, args)
        raise Refuse(f"{name}({len(args)} args) has no matching declaration")

    def method_call(self, receiver, name: str, args: list):
        if isinstance(receiver, tuple) and receiver and receiver[0] == "new":
            return self.new_call(receiver, name, args)
        if receiver is None and name in ("isStarted", "isCreated", "isCompleted", "isCond", "getCond"):
            # ``qs == null && ...`` composed into one condition is the same guard as ``qs != null``.
            return False
        if isinstance(receiver, QuestStateModel):
            return self.state_call(receiver, name, args)
        if isinstance(receiver, Player):
            return self.player_call(receiver, name, args)
        if isinstance(receiver, Npc):
            return self.npc_call(receiver, name, args)
        if isinstance(receiver, str) and receiver in STATIC_OWNERS:
            return self.static_call(receiver + "." + name, args)
        if isinstance(receiver, str):
            return self.string_call(receiver, name, args)
        if isinstance(receiver, tuple) and receiver and receiver[0] == "this":
            return self.static_call(name, args)
        if isinstance(receiver, dict):
            return self.map_call(receiver, name, args)
        if isinstance(receiver, (list, tuple)):
            return self.list_call(receiver, name, args)
        raise Refuse(f"method {name} on {type(receiver).__name__}")

    def new_call(self, receiver, name: str, args: list):
        """A ``new`` object held in a constant: Mobius quests model items as ``ItemHolder(id, count)``."""
        typ, ctor_args = receiver[1], receiver[2]
        if typ.endswith("Holder") or typ in ("ItemHolder", "ItemChanceHolder"):
            item_id, count = ctor_args[0], (ctor_args[1] if len(ctor_args) > 1 else 1)
            if name == "getId":
                return item_id
            if name == "getCount":
                return count
        if name == "toString":
            return str(ctor_args)
        raise Refuse(f"{typ}.{name}")

    def string_call(self, value: str, name: str, args: list):
        if name in ("getSimpleName", "getName", "toString", "intern"):
            return value
        if name == "equals":
            return value == args[0]
        if name == "equalsIgnoreCase":
            return value.lower() == str(args[0]).lower()
        if name == "length":
            return len(value)
        if name == "isEmpty":
            return value == ""
        if name == "contains":
            return str(args[0]) in value
        if name == "startsWith":
            return value.startswith(str(args[0]))
        if name == "endsWith":
            return value.endswith(str(args[0]))
        if name == "substring":
            end = int(args[1]) if len(args) > 1 else None
            return value[int(args[0]):end]
        if name == "indexOf":
            return value.find(str(args[0]))
        if name == "charAt":
            return value[int(args[0])]
        if name == "toLowerCase":
            return value.lower()
        if name == "toUpperCase":
            return value.upper()
        if name == "trim":
            return value.strip()
        if name == "concat":
            return value + str(args[0])
        if name == "toString":
            return value
        if name == "replace":
            return value.replace(str(args[0]), str(args[1]))
        if name == "replaceAll":
            import re as _re
            return _re.sub(str(args[0]), str(args[1]), value)
        if name == "split":
            import re as _re
            return _re.split(str(args[0]), value)
        if name == "compareTo":
            other = str(args[0])
            return (value > other) - (value < other)
        if name == "matches":
            import re as _re
            return _re.fullmatch(str(args[0]), value) is not None
        if name == "containsIgnoreCase":
            return str(args[0]).lower() in value.lower()
        if name == "valueOf":
            return str(args[0])
        raise Refuse(f"String.{name}")

    # QuestState
    def state_call(self, state, name: str, args: list):
        if state is None:
            # Mobius callers guard ``qs != null`` themselves; reaching here means the guard failed.
            raise Refuse(f"QuestState.{name} on a null row")
        if name == "getState":
            return state.state
        if name == "isCreated":
            return state.is_created()
        if name == "isStarted":
            return state.is_started()
        if name == "isCompleted":
            return state.is_completed()
        if name == "getCond":
            return state.cond
        if name == "isCond":
            return state.cond == int(args[0])
        if name == "setCond":
            state.set_cond(args[0])
            return None
        if name == "startQuest":
            state.start_quest()
            return None
        if name == "exitQuest":
            first = args[0] if args else False
            if isinstance(first, bool):
                repeatable = first
            else:
                repeatable = int(first) == 1
            state.exit_quest(repeatable)
            return None
        if name == "getQuest":
            return ("quest", self.quest_id)
        if name == "getPlayer":
            return self.player
        if name == "set":
            state.set(str(args[0]), args[1])
            return None
        if name == "get":
            return state.get(str(args[0]))
        if name == "getInt":
            return state.get_int(str(args[0]))
        if name == "isSet":
            return state.is_set(str(args[0]))
        if name == "unset":
            state.unset(str(args[0]))
            return None
        if name == "setMemoState":
            state.set_memo(args[0])
            return None
        if name == "getMemoState":
            return state.get_memo()
        if name == "isMemoState":
            return state.get_memo() == int(args[0])
        if name == "setMemoStateEx":
            state.set_memo_ex(args[0], args[1])
            return None
        if name == "getMemoStateEx":
            return state.get_memo_ex(args[0])
        if name in ("playSound", "showQuestionMark", "playTutorialVoice", "showHtmlFile",
                    "setRestartTime", "addRadar", "removeRadar", "giveItemRandomly"):
            return None
        raise Refuse(f"QuestState.{name}")

    # Player
    def player_call(self, player: Player, name: str, args: list):
        if name == "getRace":
            return player.race
        if name == "getLevel":
            return player.level
        if name == "getClassId":
            return player.class_id
        if name == "getBaseClass":
            return player.class_id
        if name == "isMageClass":
            return player.is_mage_class()
        if name == "getName":
            return player.name
        if name == "getAdena":
            # Adena is the character's cash column, kept beside the quest bag (Mobius ``getAdena``).
            return self.journal.adena
        if name == "getObjectId":
            return player.object_id
        if name == "isInParty":
            return player.in_party
        if name == "isDead":
            return False
        if name == "getTarget":
            return None
        if name == "teleToLocation":
            self.journal.teleports.append((int(args[0]), int(args[1]), int(args[2])))
            return None
        if name == "setNoble":
            self.journal.noble = bool(args[0])
            return None
        if name == "setClassId":
            self.journal.class_change = int(args[0])
            return None
        if name == "getQuestState":
            # ``player.getQuestState("Q00017_LightAndDarkness")`` reads another quest's row; the class
            # simple name carries the id (Mobius script classes are named ``Q00NNN_Name``).
            if args:
                other = _quest_id_of(str(args[0]))
                if other is None:
                    raise Refuse(f"getQuestState({args[0]}) is not a quest class name")
                return self.journal.row(other, False)
            return self.journal.row(self.quest_id, False)
        if name in ("sendPacket", "broadcastPacket", "sendMessage", "reduceCurrentHp", "doDie",
                    "addDamageHate", "setRunning", "setTarget"):
            return None
        raise Refuse(f"Player.{name}")

    # Npc
    def npc_call(self, npc: Npc, name: str, args: list):
        if name == "getId":
            return npc.npc_id
        if name == "getObjectId":
            return 900000 + npc.npc_id
        if name in ("getX", "getY", "getZ"):
            return 0
        if name in ("say", "broadcastPacket", "getAI", "isDead", "addDamageHate", "setRunning",
                    "getSummonedNpcCount", "deleteMe", "getTemplate"):
            return 0 if name in ("getSummonedNpcCount",) else None
        raise Refuse(f"Npc.{name}")

    def map_call(self, mapping: dict, name: str, args: list):
        if name == "get":
            return mapping.get(args[0])
        if name == "put":
            mapping[args[0]] = args[1]
            return None
        if name == "containsKey":
            return args[0] in mapping
        if name == "keySet":
            return list(mapping.keys())
        if name == "entrySet":
            return [(k, v) for k, v in mapping.items()]
        raise Refuse(f"Map.{name}")

    def list_call(self, seq, name: str, args: list):
        if name == "add":
            seq.append(args[0])
            return True
        if name == "size":
            return len(seq)
        if name == "get":
            return seq[int(args[0])]
        if name == "getKey":
            return seq[0]
        if name == "getValue":
            return seq[1]
        if name == "contains":
            return args[0] in seq
        if name == "indexOf":
            try:
                return seq.index(args[0])
            except ValueError:
                return -1
        if name == "isEmpty":
            return not seq
        raise Refuse(f"List.{name}")

    # ---- model API (static helpers of AbstractScript / Quest) ----------------------------
    def api_getName(self):
        """Implicit-``this`` ``getName()`` used as ``getQuestState(getName())``: the script class name."""
        return self.cls["name"]

    def api_getQuestState(self, player, create=False):
        if not isinstance(player, Player):
            raise Refuse("getQuestState on a non-player")
        return self.journal.row(self.quest_id, bool(create))

    def api_getQuestStateByName(self, player, name):
        raise Refuse("getQuestState(String)")

    def api_hasQuestItems(self, player, *item_ids):
        for item_id in _flatten(item_ids):
            if self.journal.count(int(item_id)) <= 0:
                return False
        return True

    def api_hasItem(self, player, *item_ids):
        for spec in _flatten(item_ids):
            item_id = spec
            if isinstance(spec, tuple) and spec and spec[0] == "new":
                item_id = spec[2][0] if spec[2] else None
            if item_id is None or self.journal.count(int(item_id)) <= 0:
                return False
        return True

    def api_takeItem(self, player, *item_ids):
        for spec in _flatten(item_ids):
            item_id = spec
            if isinstance(spec, tuple) and spec and spec[0] == "new":
                item_id = spec[2][0] if spec[2] else None
            if item_id is not None:
                self.journal.take_item(int(item_id), 1)
        return True

    def api_hasAtLeastOneQuestItem(self, player, *item_ids):
        return any(self.journal.count(int(i)) > 0 for i in _flatten(item_ids))

    def api_getQuestItemsCount(self, player, *item_ids):
        return sum(self.journal.count(int(i)) for i in _flatten(item_ids))

    def api_giveItems(self, *raw):
        """``giveItems(player, itemId, count)`` and the ``ItemHolder`` form ``giveItems(player, holder)``."""
        values = _flatten(raw)
        values = [v for v in values if not isinstance(v, Npc)]
        if not values:
            raise Refuse("giveItems without a player")
        item_id, count = _item_spec(values[1]) if len(values) > 1 else (None, None)
        if item_id is None:
            raise Refuse("giveItems without an item")
        if len(values) > 2 and isinstance(values[2], int) and not isinstance(values[2], bool):
            count = int(values[2])
        self.journal.add_item(int(item_id), int(count))
        if self.journal.item_caps.get(int(item_id), 0) > 0:
            self.journal.capped_drops.add(int(item_id))
        return None

    def api_rewardItems(self, *raw):
        values = [v for v in _flatten(raw) if not isinstance(v, Npc)]
        if len(values) < 2:
            raise Refuse("rewardItems without an item")
        item_id, count = _item_spec(values[1])
        if item_id is None:
            raise Refuse("rewardItems without an item")
        if len(values) > 2 and isinstance(values[2], int) and not isinstance(values[2], bool):
            count = int(values[2])
        self.journal.add_item(int(item_id), int(count))
        # ``rewardItems`` is the same grant as ``giveItems`` for a drop the script caps with a count guard
        # (Q50: ``rewardItems(player, ESSENCE_OF_WIND, 1)`` under ``getQuestItemsCount(...) < 100``). It has to
        # mark the counter too, or the repeat fold cannot see that the kill grinds a capped counter to 100.
        if self.journal.item_caps.get(int(item_id), 0) > 0:
            self.journal.capped_drops.add(int(item_id))
        return None

    def api_hasAllItems(self, *raw):
        """``hasAllItems(player, checkEquipped, ItemHolder...)``: every holder must be held in full."""
        for spec in [v for v in _flatten(raw) if not isinstance(v, (Npc, bool))][1:]:
            item_id, count = _item_spec(spec)
            if item_id is None or self.journal.count(int(item_id)) < int(count):
                return False
        return True

    def api_takeAllItems(self, *raw):
        """``takeAllItems(player, ItemHolder...)``: Mobius refuses the whole list when one item is short."""
        holders = [v for v in _flatten(raw) if not isinstance(v, (Npc, bool))][1:]
        for spec in holders:
            item_id, count = _item_spec(spec)
            if item_id is None or self.journal.count(int(item_id)) < int(count):
                return False
        for spec in holders:
            item_id, count = _item_spec(spec)
            self.journal.take_item(int(item_id), int(count))
        return True

    def api_hasAllItemsById(self, *raw):
        raise Refuse("hasAllItems variant")

    def api_takeItems(self, *raw):
        """Both Mobius overloads: ``takeItems(player, itemId, amount)`` and ``takeItems(player, amount, ids...)``.

        ``amount < 0`` is Mobius "take everything" (``items.forEach(i -> takeItem(player, i, i.getCount()))``), so the
        whole held stack goes. With more than three arguments the second one is the shared amount and the rest ids.
        """
        values = _flatten(raw)
        if len(values) < 3:
            raise Refuse(f"takeItems arity {len(values)}")
        if len(values) == 3:
            _, item_id, amount = values
            self._take(item_id, amount)
            return True
        _, amount, *item_ids = values
        for item_id in item_ids:
            self._take(item_id, amount)
        return True

    def _take(self, item_id, amount) -> None:
        if isinstance(item_id, Npc):
            raise Refuse("takeItems on an npc id")
        amount = int(amount)
        self.journal.take_item(int(item_id), -1 if amount < 0 else amount)

    def api_giveAdena(self, player, count, apply_rates=False):
        self.journal.add_item(57, int(count))
        return None

    def api_addExpAndSp(self, player, exp, sp):
        self.journal.exp += int(exp)
        self.journal.sp += int(sp)
        return None

    def api_giveItemRandomly(self, player, *args):
        # Mobius signature: giveItemRandomly(player, [npc], itemId, ..., [playSound]).
        # Dropping the optional npc and the trailing playSound flag leaves 4 args for the fixed amount
        # overload (itemId, amount, limit, chance) and 5 for the random amount one
        # (itemId, min, max, limit, chance).
        args = [a for a in _flatten(args) if not isinstance(a, Npc)]
        if args and isinstance(args[-1], bool):
            args = args[:-1]
        if len(args) not in (4, 5):
            raise Refuse(f"giveItemRandomly arity {len(args)}")
        item_id = int(args[0])
        if len(args) == 5:
            min_amount, max_amount, limit, chance = args[1], args[2], args[3], args[4]
        else:
            min_amount = max_amount = args[1]
            limit, chance = args[2], args[3]
        current = self.journal.count(item_id)
        if int(limit) > 0 and current >= int(limit):
            return True
        if not self.chance(float(chance)):
            return False
        if int(min_amount) != int(max_amount):
            raise Refuse("random amount drop")
        amount = int(min_amount)
        if int(limit) > 0:
            amount = min(amount, int(limit) - current)
        self.journal.add_item(item_id, amount)
        if int(limit) > 0:
            self.journal.capped_drops.add(item_id)
        return int(limit) > 0 and current + amount >= int(limit)

    def api_Arrays_asList(self, *values):
        return _flatten(values)

    def api_Collections_emptyList(self, *args):
        return []

    def api_Collections_unmodifiableList(self, value):
        return value

    def api_List_of(self, *values):
        return _flatten(values)

    def api_Integer_parseInt(self, value, *args):
        return int(str(value).strip())

    def api_Integer_valueOf(self, value, *args):
        return int(str(value).strip())

    def api_Integer_toString(self, value):
        return str(int(value))

    def api_String_valueOf(self, value):
        return str(value)

    def api_Math_abs(self, value):
        return abs(value)

    def api_Math_min(self, *args):
        return min(args)

    def api_Math_max(self, *args):
        return max(args)

    def api_getRandom(self, *args):
        if len(args) == 1:
            return Draw(max(1, int(args[0])))
        lo, hi = int(args[0]), int(args[1])
        return Draw(max(1, hi - lo + 1))

    def api_getRandomBoolean(self):
        return self.always

    def api_Rnd_get(self, *args):
        return self.api_getRandom(*args)

    def api_Rnd_nextDouble(self):
        return self.roll()

    def api_addSpawn(self, *args):
        args = [a for a in _flatten(args) if not isinstance(a, Npc)]
        npc_id = int(args[0])
        self.journal.spawns.append(npc_id)
        return Npc(npc_id)

    def api_playSound(self, *args):
        return None

    def api_showOnScreenMsg(self, *args):
        return None

    def api_broadcastPacket(self, *args):
        return None

    def api_sendPacket(self, *args):
        return None

    def api_super_call(self, *args):
        return None

    def api_registerQuestItems(self, *args):
        return None

    def api_addStartNpc(self, *args):
        return None

    def api_addTalkId(self, *args):
        return None

    def api_addKillId(self, *args):
        return None

    def api_addAttackId(self, *args):
        return None

    def api_addAggroId(self, *args):
        return None

    def api_addSpawnId(self, *args):
        return None

    def api_addFirstTalkId(self, *args):
        return None

    # ---- party helpers (scripts that use getRandomPartyMember solo) ------------------------
    def api_getRandomPartyMember(self, player, *args):
        """Mobius solo case: no party means the player is the only candidate.

        ``getRandomPartyMember(player, cond)`` requires the row to already carry ``cond``;
        ``getRandomPartyMember(player)`` never filters; ``getRandomPartyMemberState(player, state)``
        requires the row state to match. All return ``null`` when the player does not qualify.
        """
        row = self.journal.row(self.quest_id, False)
        if not args:
            return player
        first = args[0]
        if isinstance(first, bool) or not isinstance(first, int):
            return player
        if len(args) >= 2 and isinstance(args[1], str):
            want = str(args[0])
            if row is not None and row.vars.get(args[1]) == want:
                return player
            return None
        if row is None:
            return None
        # getRandomPartyMemberState(player, (byte) state) vs getRandomPartyMember(player, cond):
        # both are "== 1" for the Interlude scripts that matter, and a cond match is the cond var.
        return player if row.cond == int(first) or row.state == int(first) else None

    def api_getRandomPartyMemberState(self, player, *args):
        """Mobius ``Quest.getRandomPartyMemberState(player, condition, playerChance, target)`` for a solo player.

        ``Quest.java``: with no party only the killer is a candidate, so the answer is that player's quest state
        when it matches — ``condition == -1`` is ``qs.isStarted()``, otherwise ``qs.isCond(condition)``.
        """
        rest = [a for a in args if not isinstance(a, Npc)]
        row = self.journal.row(self.quest_id, False)
        if row is None or not row.is_started():
            return None
        if not rest:
            return row if row.state == STARTED else None
        condition = int(rest[0])
        return row if condition == -1 or row.cond == condition else None

    def api_checkPartyMember(self, *args):
        return True

    def api_checkDistanceToTarget(self, *args):
        return True

    def api_checkPartyMemberConditions(self, *args):
        return True

    def api_getRegisteredItemIds(self, *args):
        return sorted(self.journal.quest_items_for(self.quest_id))

    def api_getNoQuestMsg(self, player):
        return "noquest"

    def api_getAlreadyCompletedMsg(self, player):
        return "alreadycompleted"

    def api_setQuestName(self, *args):
        return None

    def api_setCustomQuest(self, *args):
        return None

    def api_showOnScreenMsgStr(self, *args):
        return None

    def api_super(self, name, args):
        if name is None:
            return None
        # super.onAdvEvent -> the base returns null when the script has no branch for the event
        if name in ("onAdvEvent", "onTalk", "onKill"):
            return None
        raise Refuse(f"super.{name}(...)")

    def super_call(self, name, args, scope):
        values = None if args is None else [self.eval(a, scope) for a in args]
        return self.api_super(name, values)

    # ---- randomness ----------------------------------------------------------------------
    def roll(self) -> float:
        self.draws += 1
        return 0.0 if self.always else 0.999999

    def draw(self, bound: int) -> int:
        self.draws += 1
        return 0 if self.always else bound - 1

    def chance(self, probability: float) -> bool:
        return self.roll() < probability


def _item_spec(spec) -> tuple[int | None, int]:
    """An ``ItemHolder`` constant (``("new", "ItemHolder", [id, count])``) or a bare id with count 1."""
    if isinstance(spec, tuple) and spec and spec[0] == "new":
        args = spec[2] or []
        item_id = args[0] if args else None
        count = args[1] if len(args) > 1 else 1
        return (int(item_id), int(count)) if item_id is not None else (None, 0)
    if isinstance(spec, int) and not isinstance(spec, bool):
        return int(spec), 1
    return None, 0


def _flatten(values) -> list:
    out: list = []
    for value in values:
        if isinstance(value, (list, tuple)) and not (value and isinstance(value[0], str)):
            out.extend(value)
        else:
            out.append(value)
    return out

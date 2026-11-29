"""Builds golden scenarios by searching the Mobius script for its shortest completing path.

The oracle is the interpreter in :mod:`javainterp` over the parsed script in :mod:`javaparse`.
Nothing here reads ``data/quests`` or the Fineage engine: every expected snapshot is the Mobius
answer, produced by executing the Mobius script.

A search is a breadth-first walk over (quest row + bag) states, cheapest path first, so a scenario is
the shortest sequence of player actions that reaches the quest's completion. The walk is bounded and
deterministic; re-running the generator on the pinned Mobius tree reproduces the scenarios exactly.
"""
from __future__ import annotations

import heapq
import re

from . import facts, javainterp
from .javalex import Unsupported

_DEBUG_GATES = False
MAX_DEPTH = 80
# The whole-quest search allowance, counted in interpreted actions (not seconds), so a quest's verdict is the same
# on every machine. A quest that needs more branching than this to complete is reported with the cond it reached.
WORK_BUDGET = 60000
# A repeated kill/page click that keeps advancing (a drop counter filling to its Mobius limit) is folded
# into one step with this cap, keeping the trace short while still recording the counter every time.
MAX_REPEAT = 400

# Player variants tried in order. A quest that only starts for one race or class is covered by the
# variant that can run it; quests that reward mages and fighters differently keep the first that
# completes, and the variant name is recorded in the scenario.
VARIANTS = [
    ("human-fighter", dict(race=0, level=78, class_id=0)),
    ("human-mystic", dict(race=0, level=78, class_id=10)),
    ("elf-fighter", dict(race=1, level=78, class_id=18)),
    ("elf-mystic", dict(race=1, level=78, class_id=25)),
    ("dark-elf-fighter", dict(race=2, level=78, class_id=31)),
    ("dark-elf-mystic", dict(race=2, level=78, class_id=38)),
    ("orc-fighter", dict(race=3, level=78, class_id=44)),
    ("orc-mystic", dict(race=3, level=78, class_id=49)),
    ("dwarf-fighter", dict(race=4, level=78, class_id=53)),
]

RACE_BY_ORDINAL = {v: k for k, v in javainterp.RACE.items()}


class NoGolden(Exception):
    """The quest has no extractable golden; the message is the reported reason."""


class Step:
    __slots__ = ("kind", "npc_id", "event", "snapshot", "page", "repeat")

    def __init__(self, kind: str, npc_id: int, event, snapshot: dict, page, repeat: int = 1):
        self.kind = kind
        self.npc_id = npc_id
        self.event = event
        self.snapshot = snapshot
        self.page = page
        self.repeat = repeat


def build(quest_id: int, script_path: str) -> dict:
    """Returns a scenario dict, or raises :class:`NoGolden` with a concrete reason."""
    try:
        facts_ = facts.load(script_path)
    except Unsupported as exc:
        raise NoGolden(f"parse: {exc}") from exc
    if facts_.extends not in ("Quest", "AbstractSagaQuest"):
        raise NoGolden(f"extends {facts_.extends}, not a plain quest class")
    if facts_.extends == "AbstractSagaQuest":
        raise NoGolden("AbstractSagaQuest is covered by the saga engine, not a dialog walk")
    unit = facts_.unit
    refusal = _random_refusal(unit)
    if refusal:
        raise NoGolden(refusal)

    events = _event_names(unit)
    talk_npcs = sorted(facts_.talk_npcs | facts_.start_npcs | facts_.first_talk_npcs)
    if not talk_npcs:
        raise NoGolden("no talk NPC registered")
    # A quest with no event page a dialog links to and no kill step has nothing a player can click:
    # only the NPC's own "hello" pages, which never move the quest.
    reachable = {target for targets in facts_.links.values() for target in targets}
    if not reachable and not facts_.kill_npcs:
        raise NoGolden("no dialog page event and no kill step to drive")

    failures: list[str] = []
    has_chance_gate = _has_chance_gate(unit)
    seeds = [{}] + _item_gate_seeds(unit, facts_)
    diag: dict = {}
    # One deterministic work budget for the whole quest (every seed and every player variant). Counting interpreted
    # actions instead of seconds is what makes the catalogue reproducible: the same pinned tree gives the same
    # verdict on a workstation and on a CI runner, and a slow machine cannot turn a solved quest into a timeout.
    budget = {"used": 0}
    for seed in seeds:
        for name, variant in VARIANTS:
            if budget["used"] >= WORK_BUDGET:
                break
            try:
                scenario = _search(quest_id, facts_, variant, talk_npcs, seed, diag, budget)
            except javainterp.Refuse as exc:
                failures.append(f"{name}: model: {exc}")
                continue
            if scenario is None:
                failures.append(f"{name}: no completion")
                continue
            # A scenario that only completes when every draw is the *largest* value in its range is pinned to a
            # random quantile, not to a probability. Mobius spells a 20% drop both as ``getRandom(10) < 2`` and as
            # ``getRandom(10) > 7``; the datapack models the rate (20%), which is the gameplay rule, so the quantile
            # the "never" probe happens to land in is not something a pack row can reproduce. Such a path is
            # reported instead of being recorded as a golden the engine can only pass by accident of the probe.
            if scenario["draws"] == "never" and has_chance_gate:
                failures.append(
                    f"{name}: completion depends on a specific random quantile (the path only completes when every "
                    f"draw is the top of its range), not on the chance the datapack models")
                continue
            scenario["variant"] = name
            return _finish(scenario, facts_)
    mechanics = _unmodeled_mechanics(unit)
    if mechanics and diag:
        raise NoGolden(
            f"walk dead-ends at cond {diag.get('cond')} (page {diag.get('page')}): " + "; ".join(mechanics[:3]))
    if budget["used"] >= WORK_BUDGET:
        where = (f"at cond {diag.get('cond')} (page {diag.get('page')})" if diag
                 else "before the first talk")
        raise NoGolden(
            f"search exhausted its {WORK_BUDGET}-action work budget {where}: the walk keeps branching without "
            f"reaching completion")
    if diag:
        raise NoGolden(
            f"no completion: the walk reaches cond {diag.get('cond')} (page {diag.get('page')}) and no registered "
            f"talk / kill / page link moves it further")
    raise NoGolden("; ".join(failures[:3]) or "no completion reached")


def _item_gate_seeds(unit: dict, facts_) -> list[dict[int, int]]:
    """Starting bags worth trying for items the script gates on but does not hand out itself.

    Q42 asks for a trident (``hasQuestItems(player, TRIDENT)``) that the player buys from a shop; the quest never
    gives it, so a walk that starts with an empty bag can never reach the cond-2 branch. Those items are a
    precondition of the quest, not a step in it, so they belong in the scenario's starting bag (which the runner
    seeds before the first talk) — never in the walk, and never silently assumed: the item id is recorded in the
    start snapshot the test asserts against.
    """
    gates: dict[int, int] = {}
    quest_items = facts_.quest_items

    def note(node):
        """Record the item and the count the script demands of it (``hasAllItems`` takes the ItemHolder count)."""
        raw = node[1] if node and node[0] == "name" else None
        if raw is not None:
            holder = facts_.consts.get(raw)
            if isinstance(holder, tuple) and holder and holder[0] == "new":
                args = holder[2] if len(holder) > 2 else []
                if args and isinstance(args[0], int):
                    gates[int(args[0])] = max(
                        gates.get(int(args[0]), 0),
                        int(args[1]) if len(args) > 1 and isinstance(args[1], int) else 1)
                    return
        value = facts_.resolve(node)
        if isinstance(value, int) and not isinstance(value, bool):
            gates[value] = max(gates.get(value, 0), 1)

    def is_adena(node) -> bool:
        """``Inventory.ADENA_ID`` in a take/give argument, or a ``takeItems(player, Inventory.ADENA_ID, n)`` call."""
        if not isinstance(node, tuple):
            return False
        if node[0] == "field":
            return node[2] == "ADENA_ID"
        if node[0] == "name":
            return facts_.resolve(node) == 57
        return False

    def note_take_call(node) -> None:
        """``takeItems(player, ITEM, N)``: the count the page consumes, which the player must already hold.

        Q33 hands in 200 leather and 600 thread that the quest never drops — they are shop-bought materials, the
        same precondition as the trident of Q42, so they belong in the starting bag with the amount the script takes.
        Adena is the same column (``takeItems(player, Inventory.ADENA_ID, N)``) and is summed separately below.
        """
        args = node[3]
        # ``takeItems(player, ITEM, COUNT)``: the item is the second argument and the count the third. Nothing after
        # that is an item — iterating them all would file the count constant itself as an item id (Q33's
        # ``LEATHER_COUNT`` = 200 became a phantom item 200 in the starting bag).
        if len(args) < 2:
            return
        item_arg = args[1]
        count = facts_.resolve(args[2]) if len(args) > 2 else 1
        if is_adena(item_arg):
            if isinstance(count, int) and not isinstance(count, bool):
                adena_takes.append(int(count))
            return
        item_id = facts_.resolve(item_arg)
        if not isinstance(item_id, int) or isinstance(item_id, bool) or item_id <= 0:
            return
        # The script names the count after the item (``takeItems(player, THREAD, LEATHER_COUNT)`` — Q33 takes
        # 200 thread for a 600-thread recipe, a bug in the original we reproduce). The datapack row carries that
        # same literal, so the seed has to be the number the script passes, not a corrected one.
        gates[item_id] = max(gates.get(item_id, 0),
                             int(count) if isinstance(count, int) and not isinstance(count, bool) else 1)

    def note_count_test(node) -> None:
        """``getQuestItemsCount(ITEM) >= N`` / ``getAdena() >= N`` (and the reversed arms) -> the amount to hold.

        A guard is a precondition: the page either demands the amount ("hand in 200 leather") or refuses early when
        it is missing ("if (getAdena() < N) return ..."). Both mean the passing character holds at least the bound,
        including a strict ``<`` — the walk has to be able to take the branch that continues.
        """
        if node[0] != "binary" or node[1] not in ("<", "<=", ">", ">=", "=="):
            return
        for call_node, bound_node in ((node[2], node[3]), (node[3], node[2])):
            if not isinstance(call_node, tuple) or call_node[0] != "call":
                continue
            call = call_node[2]
            if call not in ("getQuestItemsCount", "getAdena"):
                continue
            bound = facts_.resolve(bound_node)
            if not isinstance(bound, int) or isinstance(bound, bool) or bound <= 0:
                continue
            need = bound if node[1] == "==" else (bound + 1 if node[1] in (">", "<=") else bound)
            if call == "getAdena":
                adena_bounds.append(need)
            else:
                item_id = next((facts_.resolve(a) for a in call_node[3]
                                if isinstance(facts_.resolve(a), int)), None)
                if isinstance(item_id, int) and item_id > 0:
                    gates[item_id] = max(gates.get(item_id, 0), int(need))

    adena_takes: list = []
    adena_bounds: list[int] = []

    # The item argument position of each helper; a take's third argument is the count, and a count constant must
    # never be filed as an item id (``takeItems(player, LEATHER, LEATHER_COUNT)`` would otherwise seed item 200).
    single_item = {"getQuestItemsCount": 1, "hasItem": 1, "takeItem": 1, "takeItems": 1}
    many_items = {"hasQuestItems", "hasAtLeastOneQuestItem", "hasAllItems"}
    counted_calls = {"getQuestItemsCount", "hasQuestItems", "hasAtLeastOneQuestItem", "hasItem", "hasAllItems",
                     "takeItem", "takeItems"}

    def walk(node):
        if isinstance(node, tuple):
            if node and node[0] == "call" and node[2] in counted_calls:
                args = node[3]
                if node[2] in single_item:
                    note(args[single_item[node[2]]])
                else:
                    # ``hasQuestItems(player, A, B, ...)``: a variadic list, every argument after the player.
                    for arg in args[1:]:
                        note(arg)
                if node[2] in ("takeItem", "takeItems"):
                    note_take_call(node)
            if node and node[0] == "binary":
                note_count_test(node)
            for item in node:
                walk(item)
        elif isinstance(node, list):
            for item in node:
                walk(item)

    for method in unit["class"]["methods"]:
        walk(method["body"])
    # Adena the character must already have: every threshold a page tests plus every amount a page spends along the
    # way (Q33 spends 200 000 at one page and 300 000 at the next, so the start needs the total, not the larger half).
    takes = [t for t in adena_takes if isinstance(t, int) and not isinstance(t, bool) and t > 0]
    need_adena = max(sum(takes), max(adena_bounds, default=0))
    if need_adena > 0:
        gates[57] = max(gates.get(57, 0), need_adena)
    extra = {item_id: count for item_id, count in gates.items()
             if item_id not in quest_items and item_id > 0}
    if not extra:
        return []
    # One seed holding every gated item as well as one seed per item: a script that consumes several shop-bought
    # materials at once (Q32 asks for spirit ore + thread + suede) needs them together, while a gate that only
    # inspects one must not drag arbitrary extras into the starting bag.
    seeds = [dict(extra)]
    seeds += [{item_id: count} for item_id, count in sorted(extra.items())]
    return seeds


def _quest_prerequisites(unit: dict) -> list[dict]:
    """Mobius cross-quest gates of this script: ``player.getQuestState(Other.class.getSimpleName())``.

    Interlude chains quests by reading another quest's row (Q17 Light and Darkness answers "Quest Sweet Whispers
    needs to be finished first" until Q15 is completed; Q16 refuses while Q17 is unfinished). Each entry is the other
    quest id and the phase the script branches on: ``completed`` for ``qs2.isCompleted()``, ``started`` for
    ``qs2.isStarted()``, and ``present`` for a bare ``qs2 != null``. The pack row carries the same gate, so the
    engine refuses the page exactly when the script does.
    """
    found: dict[int, str] = {}
    variables: dict[str, int] = {}

    def walk(node, env: dict[str, int]):
        if isinstance(node, tuple):
            kind = node[0]
            if kind == "block":
                inner = dict(env)
                for stmt in node[1]:
                    walk(stmt, inner)
                return
            if kind == "switch":
                # ('switch', expr, [(labels, [stmts]), ...]); a case body is its own flow.
                walk(node[1], env)
                for case in node[2]:
                    inner = dict(env)
                    for stmt in case[1]:
                        walk(stmt, inner)
                return
            if kind == "if":
                # The condition sees the current bindings; neither arm leaks into the other.
                walk(node[1], env)
                for child in node[2:]:
                    walk(child, dict(env))
                return
            if kind == "decl":
                # ('decl', 'QuestState', [('qs2', 0, ('call', ('name','player'), 'getQuestState', [classlit]))])
                for declarator in node[2]:
                    if isinstance(declarator, tuple) and len(declarator) == 3:
                        bind(declarator[0], declarator[2], env)
                return
            if kind == "assign":
                # ``qs = talker.getQuestState(Other.class.getSimpleName())`` re-points a variable; the assigned
                # expression itself can also read another quest's row (``cond(qs2 != null && qs2.isCompleted())``).
                bind(node[2], node[3], env)
                walk(node[3], env)
                return
            if kind == "call" and node[2] in ("isCompleted", "isStarted"):
                receiver = node[1]
                if isinstance(receiver, tuple) and receiver[0] == "name" and str(receiver[1]) in env:
                    phase = "completed" if node[2] == "isCompleted" else "started"
                    found[env[str(receiver[1])]] = phase
            for item in node:
                walk(item, env)
        elif isinstance(node, list):
            for item in node:
                walk(item, env)

    def bind(target, value, env: dict[str, int]):
        """Binds ``var = player.getQuestState(Other.class.getSimpleName())`` and forgets any other rebinding.

        A variable re-pointed at this quest's own row (``getQuestState(player, true)``) loses its cross-quest
        meaning, so a later ``qs.isStarted()`` on it is not a gate on the other quest (Q45 does exactly that).
        """
        if isinstance(target, str):
            name = target
        elif isinstance(target, tuple) and target[0] == "name":
            name = str(target[1])
        else:
            return
        quest_id = None
        if isinstance(value, tuple) and value[0] == "call" and value[2] == "getQuestState":
            quest_id = _class_literal_quest_id(value[3])
        if quest_id:
            env[name] = quest_id
            found.setdefault(quest_id, "present")
        else:
            env.pop(name, None)

    for method in unit["class"]["methods"]:
        walk(method["body"], dict(variables))
    return [{"quest": qid, "phase": phase} for qid, phase in sorted(found.items())
            if phase in ("started", "completed")]


def _class_literal_quest_id(args: list) -> int | None:
    """The quest id inside ``Q00015_SweetWhispers.class.getSimpleName()``."""
    if not args or not isinstance(args[0], tuple) or args[0][0] != "call":
        return None
    receiver = args[0][1]
    if not isinstance(receiver, tuple) or receiver[0] != "classlit":
        return None
    inner = receiver[1]
    name = inner[1] if isinstance(inner, tuple) and inner[0] == "name" else None
    return _quest_id_of_name(str(name)) if name else None


def _quest_id_of_name(name: str) -> int | None:
    match = re.fullmatch(r"Q(\d{1,5})(?:_.*)?", name)
    return int(match.group(1)) if match else None


def _has_chance_gate(unit: dict) -> bool:
    """True when the script compares a random draw with a bound (a drop chance or a random branch)."""
    found = False

    def walk(node):
        nonlocal found
        if found:
            return
        if isinstance(node, tuple):
            if node and node[0] == "binary" and node[1] in ("<", "<=", ">", ">="):
                for side in (node[2], node[3]):
                    if isinstance(side, tuple) and side and side[0] == "call" and side[2] in (
                            "getRandom", "getRandomBoolean"):
                        found = True
                        return
            for item in node:
                walk(item)
        elif isinstance(node, list):
            for item in node:
                walk(item)

    for method in unit["class"]["methods"]:
        walk(method["body"])
    for field in unit["class"]["fields"]:
        walk(field["init"])
    return found


def _finish(scenario: dict, facts_) -> dict:
    scenario["script"] = facts_.cls_name
    scenario["questItems"] = sorted(facts_.quest_items)
    scenario["startNpcs"] = sorted(facts_.start_npcs)
    scenario["talkNpcs"] = sorted(facts_.talk_npcs)
    scenario["killNpcs"] = sorted(facts_.kill_npcs)
    scenario["firstTalkNpcs"] = sorted(facts_.first_talk_npcs)
    return scenario


# ---- script inventory --------------------------------------------------------------------

def _event_names(unit: dict) -> list[str]:
    """Every string literal used as a ``case`` label of ``onAdvEvent``, in script order."""
    names: list[str] = []
    method = next((m for m in unit["class"]["methods"] if m.get("name") == "onAdvEvent"), None)
    if method is None:
        return names

    def walk(node):
        if isinstance(node, tuple):
            if node and node[0] == "switch":
                for labels, _stmts in node[2]:
                    for label in labels:
                        if label[0] == "lit" and isinstance(label[1], str):
                            names.append(label[1])
            for item in node:
                walk(item)
        elif isinstance(node, list):
            for item in node:
                walk(item)

    walk(method["body"])
    return names


def _random_refusal(unit: dict) -> str | None:
    """Refuse scripts whose random draws are not plain chance gates.

    A two-point probe (every draw 0 / every draw just under 1) pins down a chance gate but not a
    random index or a random amount, so those scripts are reported ``no-golden`` instead of modelled
    approximately.
    """
    bad: list[str] = []
    gates: set[int] = set()

    def is_const(node) -> bool:
        if node is None:
            return False
        if node[0] == "lit" and isinstance(node[1], int):
            return True
        if node[0] == "name":
            return True
        if node[0] == "unary" and node[1] == "-":
            return is_const(node[2])
        if node[0] == "binary" and node[1] in ("+", "-", "*", "/"):
            return is_const(node[2]) and is_const(node[3])
        return False

    # ``getRandom`` calls are chance gates either inline (``getRandom(100) < 5``) or through a local
    # (``final int chance = getRandom(1000); ... chance < 250``). Both are pinned by the two-point probe.
    gated_names: set[str] = set()

    def gate_node(node) -> bool:
        if node is None or node[0] != "binary" or node[1] not in ("<", "<=", ">", ">=", "==", "!="):
            return False
        left, right = node[2], node[3]
        # Any comparison against a draw is a chance gate: the two-point probe (0 / just under 1)
        # decides it, whether the other side is a literal or a per-character step counter.
        for call_side, other_side in ((left, right), (right, left)):
            if call_side[0] == "call" and call_side[2] == "getRandom":
                return True
            if call_side[0] == "name" and call_side[1] in gated_names:
                return True
        return False

    def find_gated_locals(node):
        """``<type> <name> = getRandom(...)`` records the name; such a draw is still a chance gate."""
        if isinstance(node, tuple):
            if node and node[0] == "decl" and len(node) >= 3:
                for item in node[2]:
                    if isinstance(item, tuple) and len(item) >= 3 and isinstance(item[0], str) \
                            and isinstance(item[2], tuple) and item[2][0] == "call" \
                            and item[2][2] == "getRandom":
                        gated_names.add(item[0])
                        gates.add(id(item[2]))
            if node and node[0] == "assign" and node[1] == "=":
                name, value = node[2], node[3]
                if isinstance(name, tuple) and name and name[0] == "name" and value[0] == "call" \
                        and value[2] == "getRandom":
                    gated_names.add(name[1])
                    gates.add(id(value))
            for item in node:
                if isinstance(item, tuple) and item and item[0] in ("decl", "assign"):
                    continue
                find_gated_locals(item)
        elif isinstance(node, list):
            for item in node:
                find_gated_locals(item)

    def find_gates(node):
        if isinstance(node, tuple):
            if node and gate_node(node):
                # remember the draw itself, which is what ``count`` sees
                for side in (node[2], node[3]):
                    if side[0] == "call" and side[2] == "getRandom":
                        gates.add(id(side))
            for item in node:
                find_gates(item)
        elif isinstance(node, list):
            for item in node:
                find_gates(item)

    def find_calls(node):
        if isinstance(node, tuple):
            if node and node[0] == "call" and node[2] in ("getRandom", "getRandomBoolean"):
                bad.append("getRandom")
            if node and node[0] == "field" and node[2] == "nextDouble":
                bad.append("Rnd.nextDouble")
            if node and node[0] == "call" and node[2] in ("shuffle", "nextInt"):
                bad.append(node[2])
            for item in node:
                find_calls(item)
        elif isinstance(node, list):
            for item in node:
                find_calls(item)

    for method in unit["class"]["methods"]:
        find_gated_locals(method["body"])
    if _DEBUG_GATES:
        print("gated", sorted(gated_names))
    for method in unit["class"]["methods"]:
        find_gates(method["body"])
        find_calls(method["body"])
    for field in unit["class"]["fields"]:
        find_calls(field["init"])
    # A gate is modelled; a bare draw outside a gate is not.
    count_random = 0
    count_gates = 0

    def count(node):
        nonlocal count_random, count_gates
        if isinstance(node, tuple):
            if node and node[0] == "call" and node[2] == "getRandom" and id(node) not in gates:
                count_random += 1
            for item in node:
                count(item)
        elif isinstance(node, list):
            for item in node:
                count(item)

    for method in unit["class"]["methods"]:
        count(method["body"])
    if count_random:
        return f"random value used as an index or amount ({count_random} draws)"
    if "shuffle" in bad:
        return "card shuffle"
    return None


# ---- search ------------------------------------------------------------------------------

def _search(quest_id: int, facts_, variant: dict, talk_npcs: list[int],
            seed: dict[int, int] | None = None, diag: dict | None = None,
            budget: dict | None = None) -> dict | None:
    """Shortest authentic path over Mobius state, ties broken by progress.

    A state is the quest rows, the bag and the page the player is looking at. The edges are the actions
    a player can take: talk to a registered quest NPC, click a bypass link the page itself offers, or
    kill a registered quest target. The walk is ordered by path length first and by accumulated Mobius
    progress second, so the scenario is the fewest clicks that complete the quest (a repeated
    "kill until the drop counter fills" branch only appears when the script really needs it), and
    zero-gain pages (pure text, "go on" links) are still traversed instead of pruned. The walk is
    bounded and deterministic, so the pinned tree reproduces the path.

    ``seed`` is the character's starting bag for items the script requires but never gives (a shop-bought
    trident). It is part of the scenario's start snapshot, so the test seeds it before the first talk.

    ``diag`` (optional) collects how far the walk got, so a dead end can be reported as the cond / page it
    stopped at instead of a bare "no completion".

    ``budget`` (optional) is the search's own deterministic bound: ``{"used": n}`` is the number of interpreted
    actions this quest has already spent, and the walk stops at ``WORK_BUDGET``. The cap is counted in actions,
    never in seconds, so the same pinned tree yields the same answer on a fast laptop and on a CI runner: a quest
    either completes inside the budget or is reported as exhausted with the cond it reached, and a slow machine
    cannot turn a solved quest into a timeout or vice versa.
    """
    player = javainterp.Player(variant["race"], variant["level"], variant["class_id"])
    seed = dict(seed or {})
    prerequisites = _quest_prerequisites(facts_.unit)

    def interpreter(book: javainterp.Journal, always: bool) -> javainterp.Interp:
        return javainterp.Interp(facts_.unit, quest_id, book, player, always=always)

    # The per-quest work budget spans both draw modes and is charged per interpreted action, not per kept state:
    # a branch that Refuses still costs interpreter time, and charging it here is what keeps the verdict the same
    # on a fast laptop and a CI runner. The charge is written into ``budget`` as it happens, so a variant that
    # exits early leaves the work it already did on the meter instead of refunding it to the next variant.
    for always in (True, False):
        book = javainterp.Journal({quest_id: sorted(facts_.quest_items)}, dict(facts_.item_caps))
        for item_id, count in seed.items():
            book.add_item(item_id, count)
        # Cross-quest prerequisites (Mobius getQuestState(Other.class.getSimpleName())) are part of the character's
        # history, not of this walk: a player starting Q17 has already finished Q15. The rows are seeded in the
        # start snapshot, so the test asserts against them exactly like any other starting state.
        for prerequisite in prerequisites:
            book.rows[prerequisite["quest"]] = javainterp.QuestStateModel(
                book, prerequisite["quest"],
                javainterp.STARTED if prerequisite["phase"] == "started" else javainterp.COMPLETED)
        start = _snapshot(book, quest_id)
        seen = {_state_key(book, quest_id, None)}
        # (depth, negative accumulated progress, sequence, book, page, path)
        queue = [(0, 10, 0, book, None, [])]
        counter = 0

        def spent() -> int:
            return (budget or {}).get("used", 0)

        def charge() -> bool:
            """Counts one interpreted action against the quest's work budget. False = budget exhausted."""
            if budget is None:
                return True
            budget["used"] = budget.get("used", 0) + 1
            return budget["used"] < WORK_BUDGET

        while queue:
            if budget is not None and spent() >= WORK_BUDGET:
                return None
            depth, neg_gain, _seq, current, page, path = heapq.heappop(queue)
            if diag is not None:
                row = current.rows.get(quest_id)
                reach = (row.cond if row is not None else -1, row.state if row is not None else -1, page)
                if reach[0] > diag.get("cond", -2) or (
                        reach[0] == diag.get("cond", -2) and reach[1] > diag.get("state", -2)):
                    diag["cond"], diag["state"], diag["page"] = reach
            if path and _is_done(current, quest_id, path):
                return _scenario(quest_id, variant, always, path, current, start)
            if depth >= MAX_DEPTH:
                continue
            for action in _candidate_actions(talk_npcs, facts_.kill_npcs,
                                             facts_.links.get(page), page, facts_.first_talk_npcs):
                if not charge():
                    return None
                after = current.clone()
                try:
                    shown = _apply(interpreter(after, always), action)
                except (Unsupported, javainterp.Refuse):
                    continue
                shown = shown if isinstance(shown, str) else None
                # A player clicking NPC X is shown a page of NPC X. Mobius scripts sometimes return another
                # NPC's page (Q1 answers a Roxxy talk with Darin's 30048-02.html); the client can only reach
                # that text through the NPC the page belongs to, so it is not a click a player can make.
                if action[0] in ("talk", "first_talk") and not page_matches_npc(shown, action[1]):
                    continue
                # A kill or a page click a player repeats until a counter fills (Mobius giveItemRandomly with a
                # limit, e.g. "30 map pieces") is one step with a repeat count, not N steps. The fold only covers
                # capped drops: repeating an uncapped one (Q169's cracked skull, given on every kill with no
                # limit) would grow the bag to an arbitrary number the scenario then asserts, which is not a step
                # the player has to take — one kill is the truthful step, and the scenario must not claim more.
                repeat = 1
                if action[0] in ("kill", "first_talk"):
                    best = after
                    best_shown = shown
                    while repeat < MAX_REPEAT:
                        if not charge():
                            return None
                        probe = best.clone()
                        probe.capped_drops.clear()
                        try:
                            probe_shown = _apply(interpreter(probe, always), action)
                        except (Unsupported, javainterp.Refuse):
                            break
                        if not probe.capped_drops:
                            break
                        if _progress(best, probe, quest_id) <= 0:
                            break
                        repeat += 1
                        best = probe
                        best_shown = probe_shown if isinstance(probe_shown, str) else best_shown
                    after, shown = best, best_shown
                key = _state_key(after, quest_id, shown)
                if key in seen:
                    continue
                seen.add(key)
                gain = _progress(current, after, quest_id)
                counter += 1
                # Every click the client can make is a step, including a page that only shows text: it is what
                # reveals the next link, so a scenario that dropped it would not be a path the player can walk.
                step = Step(action[0], action[1], action[2], _snapshot(after, quest_id), shown, repeat)
                heapq.heappush(queue, (depth + 1, neg_gain - max(gain, 1), counter, after, shown,
                                       path + [step]))
    return None


def _state_key(book: javainterp.Journal, quest_id: int, page) -> tuple:
    """The durable part of a state: every row, the bag and the rewards (not the cosmetic page alone)."""
    return (book.key(), page)


def _progress(before: javainterp.Journal, after: javainterp.Journal, quest_id: int) -> int:
    """How much closer to completion the Mobius state moved. 0 means "not a step worth recording".

    Only durable change counts: any quest row, the bag, adena, exp/SP, a spawn, a teleport. A page that only
    shows text (and the lazy CREATED row a greeting allocates) is traversed to reach its links but is not a
    step a golden asserts.
    """
    score = 0
    row_before = before.rows.get(quest_id)
    row_after = after.rows.get(quest_id)
    if row_before is None and row_after is not None:
        # Mobius allocates the CREATED row lazily inside onTalk (getQuestState(player, true)), so merely
        # greeting an NPC materializes an empty row. Nothing was achieved, so this is not a step.
        if row_after.state == javainterp.CREATED and not row_after.vars:
            row_after = None
    if row_before is None and row_after is None:
        score = 0
    elif row_after is None:
        # A repeatable quest deletes its row on completion; the caller decides that is the finish.
        score += 10_000
    elif row_before is None:
        score += 1_000
    if row_before is not None and row_after is not None:
        if row_after.state != row_before.state:
            score += 10_000 if row_after.state == javainterp.COMPLETED else 1_000
        score += max(0, row_after.cond - row_before.cond) * 200
        if row_after.vars != row_before.vars:
            score += 5
    # Anything else the step touched: another quest's row (prerequisite state), the bag, rewards, a spawn.
    if before.items != after.items:
        score += 50
    if before.adena != after.adena:
        score += 20
    if (before.exp, before.sp) != (after.exp, after.sp):
        score += 20
    if score == 0 and before.key() != after.key():
        score = 1
    if score == 0 and (before.spawns, before.teleports, before.noble, before.social, before.class_change) != \
            (after.spawns, after.teleports, after.noble, after.social, after.class_change):
        score = 1
    return score


def _row_key(book: javainterp.Journal, quest_id: int) -> tuple:
    row = book.rows.get(quest_id)
    return row.key() if row is not None else ("absent",)


def _npc_of_page(page: str, talk_npcs: list[int]) -> int | None:
    """The NPC a page belongs to: the 5-digit prefix the client shows it from ("30048-06.htm")."""
    prefix = page.split("-")[0]
    if prefix.isdigit() and len(prefix) == 5:
        return int(prefix)
    return None


def _unmodeled_mechanics(unit: dict) -> list[str]:
    """Quest mechanics the dialog walk cannot perform, in the order a player would meet them.

    The walk only has the three actions a golden can replay — talk to a registered NPC, click a bypass the
    current page offers, kill a registered target. A script that finishes through a spawned helper, a timer, a
    walking route or a ``onCreatureSee`` hook needs a world the scenario does not model, so when the walk
    dead-ends the reason must name that mechanic instead of the generic "no completion".
    """
    found: list[str] = []

    def note(label: str) -> None:
        if label not in found:
            found.append(label)

    def walk(node) -> None:
        if isinstance(node, tuple):
            if node and node[0] == "call" and node[2] in (
                    "addSpawn", "startQuestTimer", "addSpawnId", "addCreatureSeeId", "addRouteFinishedId",
                    "addEnterZoneId", "addSkillSeeId", "addAggroRangeEnterId", "addMoveFinishedId"):
                note(f"script hook {node[2]} (a spawned helper / timer / world event the walk cannot replay)")
            elif node and node[0] == "call" and node[1] is not None and node[1] == ("name", "WalkingManager"):
                note("WalkingManager route (the walk cannot follow a moving NPC)")
            for item in node:
                walk(item)
        elif isinstance(node, list):
            for item in node:
                walk(item)

    for method in unit["class"]["methods"]:
        walk(method["body"])
    return found


def _candidate_actions(talk_npcs: list[int], kill_npcs,
                       offered: list[str] | None = None, page: str | None = None,
                       first_talk_npcs: list[int] | None = None) -> list[tuple]:
    """Deterministic action order: the page's own links, then talks, then kills.

    A bypass is sent to the NPC the page belongs to (its number prefix); the client only offers pages
    the current page links to, so this is the click a player can make and nothing else. Event names the
    script handles but no page links to are not reachable by a player and are never walked.
    """
    out: list[tuple] = []
    seen: set[tuple] = set()
    for event in offered or []:
        npc_id = _npc_of_page(event, talk_npcs) or _npc_of_page(page or "", talk_npcs)
        if npc_id is None:
            continue
        key = ("adv_event", npc_id, event)
        if key in seen:
            continue
        seen.add(key)
        out.append(key)
    for npc_id in talk_npcs:
        key = ("talk", npc_id, None)
        if key not in seen:
            seen.add(key)
            out.append(key)
    for npc_id in sorted(first_talk_npcs or ()):
        key = ("first_talk", npc_id, None)
        if key not in seen:
            seen.add(key)
            out.append(key)
    for npc_id in sorted(kill_npcs):
        key = ("kill", npc_id, None)
        if key not in seen:
            seen.add(key)
            out.append(key)
    return out


def _is_done(book: javainterp.Journal, quest_id: int, path: list) -> bool:
    """Completed, or (repeatable) the row was deleted after a recorded completion."""
    row = book.rows.get(quest_id)
    if row is None:
        return bool(path) and row_was_present(path, quest_id)
    return row.state == javainterp.COMPLETED


def row_was_present(path: list, quest_id: int) -> bool:
    for step in path:
        row = (step.snapshot.get("rows") or {}).get(str(quest_id))
        if row is not None and row.get("state") == javainterp.COMPLETED:
            return True
    return False


def _apply(interp: javainterp.Interp, action: tuple):
    kind, npc_id, event = action
    npc = javainterp.Npc(npc_id)
    if kind == "talk":
        return interp.on_talk(npc)
    if kind == "adv_event":
        return interp.on_adv_event(event, npc)
    if kind == "first_talk":
        return interp.on_first_talk(npc)
    return interp.on_kill(npc)


def page_matches_npc(shown, npc_id: int) -> bool:
    """A page a player can actually be shown: the dialog window belongs to the NPC being talked to.

    Mobius hands ``onTalk`` the page of whichever NPC the player clicked, so a script branch that returns
    ``30048-02.html`` while the player talks to Roxxy (30006) never reaches the client. Generic pages
    (``noquest.htm``, ``AlreadyCompleted``) carry no NPC number and are accepted.
    """
    if not isinstance(shown, str) or not shown:
        return True
    prefix = shown.split("-")[0]
    return not (prefix.isdigit() and len(prefix) == 5) or int(prefix) == int(npc_id)


def _snapshot(book: javainterp.Journal, quest_id: int) -> dict:
    snap = book.snapshot()
    snap["questId"] = quest_id
    return snap


def _scenario(quest_id: int, variant: dict, always: bool, path: list[Step], book: javainterp.Journal,
              start: dict) -> dict:
    return {
        "questId": quest_id,
        "draws": "always" if always else "never",
        "player": {"race": RACE_BY_ORDINAL[variant["race"]], "level": variant["level"],
                   "classId": variant["class_id"]},
        "start": start,
        "steps": [
            {
                "kind": step.kind,
                "npcId": step.npc_id,
                **({"event": step.event} if step.event else {}),
                "expect": step.snapshot,
                **({"page": step.page} if step.page else {}),
                **({"repeat": step.repeat} if step.repeat > 1 else {}),
            }
            for step in path
        ],
        "final": _snapshot(book, quest_id),
    }

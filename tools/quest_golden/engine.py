"""Maps a Mobius scenario onto the Fineage quest pack, so a golden is runnable by the engine.

The oracle walks the Mobius script, so a step's event is the page the Mobius ``onAdvEvent`` returned
(``30048-06.htm``). The datapack renames those pages (``30048-event-30048-06-005.htm``) and normalizes some
event labels, so the event name kept in a datapack row is not always the Mobius string. This module resolves
the step to the datapack's own event name and refuses the scenario when the pack has no matching row:
a golden the engine cannot address is not a golden.

Resolution order per step, all data-driven and deterministic:

1. the Mobius event string is already an event name of that NPC in the pack;
2. the pack row whose dialog HTML is the Mobius page (the page the player is shown must be the same page);
3. the pack row whose dialog file name equals the Mobius page name modulo zero padding and extension.
"""
from __future__ import annotations

import glob
import json
import os
import re


class Unmapped(Exception):
    """The pack has no row for a step; the message is the reported reason."""


def _norm_html(text: str) -> str:
    text = re.sub(r"<a\s+action=\"[^\"]*\"\s*>", "", text)
    text = re.sub(r"<[^>]+>", " ", text)
    return re.sub(r"\s+", " ", text).strip()


def _norm_name(name: str) -> str:
    base = os.path.splitext(os.path.basename(name))[0]
    return "-".join(str(int(part)) if part.isdigit() else part for part in re.split(r"([-_])", base))


def _page_names(body_name: str) -> set[str]:
    """The Mobius page stems a pack dialog file stands for.

    A pack file is named ``<owner npc>-<hook>-<mobius stem>[-<index>].htm``: ``30048-event-30048-03-002.htm`` is the
    ``30048-03`` page (and ``30386-event-30034-02-012.htm`` is ``30034-02``, whose owner is a different NPC). The port
    dropped the extension (Mobius serves ``30048-03.html``, the pack stores ``…-002.htm``) and rewrote the body text,
    so the stem is the only stable identity a step can be matched by. A file that does not follow the convention
    yields no stem, so it never matches by accident.
    """
    base = os.path.splitext(os.path.basename(body_name))[0]
    parts = base.split("-")
    for index in range(len(parts) - 2):
        if parts[index] == "event":
            return {f"{parts[index + 1]}-{parts[index + 2]}"}
    return set()


def _page_path(folder: str, page: str) -> str | None:
    path = os.path.join(folder, page)
    if os.path.exists(path):
        return path
    alt = path[:-4] + (".html" if path.endswith(".htm") else ".htm")
    return alt if os.path.exists(alt) else None


def _pack_dir(root: str, quest_id: int) -> str | None:
    hits = glob.glob(os.path.join(root, "data", "quests", f"{quest_id:05d}_*"))
    for folder in hits:
        if os.path.exists(os.path.join(folder, "quest.json")):
            return folder
    return None


def remap(root: str, mobius_folder: str, quest_id: int, scenario: dict) -> dict:
    """Returns the scenario with datapack event names, or raises :class:`Unmapped`."""
    folder = _pack_dir(root, quest_id)
    if folder is None:
        raise Unmapped("no data/quests pack")
    pack = json.load(open(os.path.join(folder, "quest.json"), encoding="utf-8"))
    rows = [d for d in pack.get("dialogs") or [] if d.get("hook") == "event"]
    by_npc: dict[int, list[tuple[str, str, str]]] = {}
    for row in rows:
        html_file = row.get("htmlFile") or ""
        body = ""
        if html_file:
            path = os.path.join(folder, html_file)
            body = open(path, encoding="utf-8", errors="replace").read() if os.path.exists(path) else ""
        else:
            body = row.get("html") or ""
        by_npc.setdefault(int(row["npcId"]), []).append(
            (str(row.get("event") or ""), _norm_html(body), html_file))

    talk_npcs = {int(d["npcId"]) for d in pack.get("dialogs") or [] if d.get("hook") in ("talk", "first_talk")}
    steps = []
    # A pack row's `when` describes the state the player is in *before* they act (that is what the engine matches),
    # while a golden step's `expect` is the state *after* it. So reachability is checked against the previous step's
    # snapshot, which is exactly the state the engine will see when it is asked to serve this step.
    before = scenario.get("start") or {}
    for index, step in enumerate(scenario["steps"]):
        npc = int(step["npcId"])
        if step["kind"] == "adv_event":
            step = dict(step)
            step["event"] = _resolve_event(mobius_folder, npc, step, by_npc)
        elif step["kind"] in ("talk", "first_talk") and npc not in talk_npcs:
            raise Unmapped(f"step talks to npc {npc}, which the pack has no talk row for")
        elif step["kind"] == "kill":
            step = dict(step)
        _check_reachable(pack, quest_id, index, step, before)
        before = step.get("expect") or {}
        steps.append(step)
    out = dict(scenario)
    out["steps"] = steps
    return out


# ---- pack-side reachability -----------------------------------------------------------------

# Which stored phase each pack `when` value accepts, as the engine matches it (QuestMachine.WhenMatches).
_WHEN_PHASE = {
    "absent": None,          # no row at all
    "present": "present",    # any row, any phase
    "any": "present",
    "created": 0,
    "started": 1,
    "completed": 2,
}


def _row_phase(snapshot: dict, quest_id: int) -> int | None:
    """The stored row phase in a snapshot, in the engine's row model (None = the row does not exist).

    Mobius allocates the player's row lazily inside ``onTalk`` (``getQuestState(player, true)``) and it sits in
    ``CREATED`` with no stored progress until the script writes something. This engine models that empty row as "no
    row at all": nothing materializes it, every intro page is ``when: absent``, and ``QuestGoldenScenarioTests``
    seeds/skips empty ``CREATED`` rows. So an empty ``CREATED`` row and a missing row are the same answer for a
    pack state gate, and comparing the raw Mobius phase against a pack ``when`` would report a divergence that the
    engine does not have.
    """
    row = (snapshot.get("rows") or {}).get(str(quest_id))
    if row is None:
        return None
    state = int(row.get("state", -1))
    if state == 0 and not (row.get("vars") or {}):
        return None
    return state


def _check_reachable(pack: dict, quest_id: int, index: int, step: dict, before: dict) -> None:
    """Refuse a step whose traced state no pack row of that (hook, npc, event) can match.

    The golden is only worth something if the engine can serve the step at all. This checks the durable gates the
    pack row declares (``when`` against the row phase the script has at that point, and the item gates) using the
    scenario's own expected snapshot as the player state. A row that exists but is marked ``started`` when the player
    is still ``created`` (the classic porting slip) is caught here instead of at replay time, and the manifest then
    says why the quest has no runnable golden. ``before`` is the snapshot the previous step produced.
    """
    hook = {"adv_event": "event", "talk": "talk", "first_talk": "first_talk", "kill": "kill"}[step["kind"]]
    npc = int(step["npcId"])
    event = str(step.get("event") or "")
    candidates = []
    for row in pack.get("dialogs") or []:
        if row.get("hook") != hook or int(row.get("npcId", 0)) != npc:
            continue
        if hook == "event" and str(row.get("event") or "") != event:
            continue
        candidates.append(row)
    if not candidates:
        if hook in ("talk", "first_talk") or hook == "kill":
            raise Unmapped(f"the pack has no {hook} row for npc {npc}")
        raise Unmapped(f"the pack has no event row {event!r} for npc {npc}")

    phase = _row_phase(before, quest_id)
    items = {int(k): int(v) for k, v in ((before.get("items") or {})).items()}
    row_cond = ((before.get("rows") or {}).get(str(quest_id)) or {}).get("cond")
    for row in candidates:
        if _when_accepts(row.get("when"), phase) and _gates_accept(row, items, row_cond):
            return
    accepted = sorted({str(row.get("when") or "?") for row in candidates})
    raise Unmapped(
        f"no pack {hook} row for npc {npc}{(f' event {event!r}' if hook == 'event' else '')} can match the traced "
        f"state (script row phase {phase}, pack when {', '.join(accepted or ['-'])}); the pack's state gate diverges "
        "from Mobius")


def _when_accepts(when, phase: int | None) -> bool:
    want = _WHEN_PHASE.get(str(when), "present")
    if want is None:
        return phase is None
    if want == "present":
        return phase is not None
    return phase == want


def _gates_accept(row: dict, items: dict[int, int], cond) -> bool:
    """The item/cond conditions the pack row adds on top of ``when``."""
    if cond is not None and row.get("cond") is not None and int(row.get("cond")) != int(cond):
        return False
    for item_id in row.get("hasItems") or []:
        if items.get(int(item_id), 0) <= 0:
            return False
    if row.get("hasItem") is not None and items.get(int(row["hasItem"]), 0) < int(row.get("minCount") or 1):
        return False
    for item_id in row.get("lacksItems") or []:
        if items.get(int(item_id), 0) > 0:
            return False
    for item_id, need in (row.get("atLeast") or {}).items():
        if items.get(int(item_id), 0) < int(need):
            return False
    return True


def _resolve_event(mobius_folder: str, npc: int, step: dict,
                   by_npc: dict[int, list[tuple[str, str, str]]]) -> str:
    rows = by_npc.get(npc) or []
    if not rows:
        raise Unmapped(f"adv_event at npc {npc} but the pack has no event row for that npc")
    event = str(step.get("event") or "")
    names = {row[0] for row in rows}
    if event in names:
        return event
    # A Mobius event key is the page name it serves (``31508-02.html``); the pack keys the same event by its stem
    # (``31508-02``) because the served extension is a Mobius detail the engine does not dispatch on.
    stem = os.path.splitext(event)[0]
    if os.path.splitext(event)[1] in (".html", ".htm") and stem in names:
        return stem

    page = str(step.get("page") or "")
    path = _page_path(mobius_folder, page) if page else None
    if path is not None:
        shown = _norm_html(open(path, encoding="utf-8", errors="replace").read())
        hits = {row[0] for row in rows if row[1] == shown}
        if len(hits) == 1:
            return hits.pop()
        if len(hits) > 1:
            raise Unmapped(f"Mobius page {page} at npc {npc} matches several pack events {sorted(hits)}")

    if page:
        parts = os.path.splitext(page)[0].split("-")
        wanted = f"{parts[0]}-{parts[-1]}" if len(parts) >= 2 and parts[0].isdigit() \
            and parts[-1].isdigit() else ""
        hits = {row[0] for row in rows if wanted and row[2] and wanted in _page_names(row[2])}
        if len(hits) == 1:
            return hits.pop()
        if len(hits) > 1:
            raise Unmapped(f"Mobius page {page} at npc {npc} matches several pack events {sorted(hits)}")
    raise Unmapped(f"Mobius event {event!r} (page {page!r}) at npc {npc} has no pack row")

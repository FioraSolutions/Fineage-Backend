#!/usr/bin/env python3
"""Mobius CT0 newbie tutorial → three hidden script states in data/quests (issue #1203).

* 00255_tutorial      — ``quests/Q00255_Tutorial`` (``super(-1, "Tutorial")``): the event machine behind the tutorial
                         window, voices, question marks, client events and the first radar marks.
* 00999_t0_tutorial    — ``quests/Q00999_T0Tutorial`` (a ``Script``): Newbie Helper → Gremlin → Blue Gem → Grand Master.
* 00256_newbie_helper  — ``ai/others/NewbieHelper`` (a ``Script``): the Newbie Guide's one-time gift at Q255 ``Ex == 4``.

Every branch below is one ``if`` of the Mobius source, in source order (the first matching row wins, as the first
true ``if`` does). Q255 events arrive with npcId 0 (Mobius ``notifyEvent(evt, null, player)``) and are named the way
``onEvent`` reads them: ``TE02`` is ``TE`` + ``parseInt("02")`` = ``TE2`` (see ``TutorialScript.Event``). Tutorial
pages keep their Mobius file names in the quest folder (``showTutorialHTML``). Run gen_drop_items +
gen_quest_item_flags after.
"""
from __future__ import annotations

import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
import questio

QROOT = questio.mobius_quest_root()
Q255, Q999, Q256 = 255, 999, 256
SCRIPT_255, SCRIPT_999 = "Q00255_Tutorial", "Q00999_T0Tutorial"
TUTORIAL_SOUND = "ItemSound.quest_tutorial"
BLUE_GEM = 6353
SS, SPS = 5789, 5790
REC_01, REC_02, LEAF, BLOOD, LICENSE, VOUCHER = 1067, 1068, 1069, 1070, 1498, 1496
TOKEN, SCROLL = 8542, 8594

# Interlude base classes (PlayerClass.level() == 0) and first classes (level() == 1), as Q00255 lists them.
BASE_CLASSES = [0, 10, 18, 25, 31, 38, 44, 49, 53]
FIRST_CLASSES = [1, 4, 7, 11, 15, 19, 22, 26, 29, 32, 35, 39, 42, 45, 47, 50, 54, 56]
# player.isMageClass() && classId != 49 at base level (orc mystic is a mage that the tutorial treats as a fighter).
NON_ORC_MAGE_BASE = [10, 25, 38]

# ---- Q00255_Tutorial tables (Mobius source order) --------------------------------------------------------------
QTEXMTWO = {0: ("tutorial_voice_001a", "tutorial_human_fighter001.htm"),
            10: ("tutorial_voice_001b", "tutorial_human_mage001.htm"),
            18: ("tutorial_voice_001c", "tutorial_elven_fighter001.htm"),
            25: ("tutorial_voice_001d", "tutorial_elven_mage001.htm"),
            31: ("tutorial_voice_001e", "tutorial_delf_fighter001.htm"),
            38: ("tutorial_voice_001f", "tutorial_delf_mage001.htm"),
            44: ("tutorial_voice_001g", "tutorial_orc_fighter001.htm"),
            49: ("tutorial_voice_001h", "tutorial_orc_mage001.htm"),
            53: ("tutorial_voice_001i", "tutorial_dwarven_fighter001.htm")}
CEEa = {0: ("tutorial_human_fighter007.htm", -71424, 258336, -3109),
        10: ("tutorial_human_mage007.htm", -91036, 248044, -3568),
        18: ("tutorial_elf007.htm", 46112, 41200, -3504),
        25: ("tutorial_elf007.htm", 46112, 41200, -3504),
        31: ("tutorial_delf007.htm", 28384, 11056, -4233),
        38: ("tutorial_delf007.htm", 28384, 11056, -4233),
        44: ("tutorial_orc007.htm", -56736, -113680, -672),
        49: ("tutorial_orc007.htm", -56736, -113680, -672),
        53: ("tutorial_dwarven_fighter007.htm", 108567, -173994, -406)}
QMCa = {0: ("tutorial_fighter017.htm", -83165, 242711, -3720),
        10: ("tutorial_mage017.htm", -85247, 244718, -3720),
        18: ("tutorial_fighter017.htm", 45610, 52206, -2792),
        25: ("tutorial_mage017.htm", 45610, 52206, -2792),
        31: ("tutorial_fighter017.htm", 10344, 14445, -4242),
        38: ("tutorial_mage017.htm", 10344, 14445, -4242),
        44: ("tutorial_fighter017.htm", -46324, -114384, -200),
        49: ("tutorial_fighter017.htm", -46305, -112763, -200),
        53: ("tutorial_fighter017.htm", 115447, -182672, -1440)}
QMCb = {0: "tutorial_human009.htm", 10: "tutorial_human009.htm", 18: "tutorial_elf009.htm",
        25: "tutorial_elf009.htm", 31: "tutorial_delf009.htm", 38: "tutorial_delf009.htm",
        44: "tutorial_orc009.htm", 49: "tutorial_orc009.htm", 53: "tutorial_dwarven009.htm"}
QMCc = {0: "tutorial_21.htm", 10: "tutorial_21a.htm", 18: "tutorial_21b.htm", 25: "tutorial_21c.htm",
        31: "tutorial_21g.htm", 38: "tutorial_21h.htm", 44: "tutorial_21d.htm", 49: "tutorial_21e.htm",
        53: "tutorial_21f.htm"}
TCLa = {1: "tutorial_22w.htm", 4: "tutorial_22.htm", 7: "tutorial_22b.htm", 11: "tutorial_22c.htm",
        15: "tutorial_22d.htm", 19: "tutorial_22e.htm", 22: "tutorial_22f.htm", 26: "tutorial_22g.htm",
        29: "tutorial_22h.htm", 32: "tutorial_22n.htm", 35: "tutorial_22o.htm", 39: "tutorial_22p.htm",
        42: "tutorial_22q.htm", 45: "tutorial_22i.htm", 47: "tutorial_22j.htm", 50: "tutorial_22k.htm",
        54: "tutorial_22l.htm", 56: "tutorial_22m.htm"}
TCLb = {4: "tutorial_22aa.htm", 7: "tutorial_22ba.htm", 11: "tutorial_22ca.htm", 15: "tutorial_22da.htm",
        19: "tutorial_22ea.htm", 22: "tutorial_22fa.htm", 26: "tutorial_22ga.htm", 32: "tutorial_22na.htm",
        35: "tutorial_22oa.htm", 39: "tutorial_22pa.htm", 50: "tutorial_22ka.htm"}
TCLc = {4: "tutorial_22ab.htm", 7: "tutorial_22bb.htm", 11: "tutorial_22cb.htm", 15: "tutorial_22db.htm",
        19: "tutorial_22eb.htm", 22: "tutorial_22fb.htm", 26: "tutorial_22gb.htm", 32: "tutorial_22nb.htm",
        35: "tutorial_22ob.htm", 39: "tutorial_22pb.htm", 50: "tutorial_22kb.htm"}

# ---- ops -------------------------------------------------------------------------------------------------------
tutorial_pages: set[str] = set()


def voice(name): return {"op": "voice", "name": name}
def sound(): return {"op": "sound", "name": TUTORIAL_SOUND}
def qm(n): return {"op": "tutorial_ui", "kind": "question_mark", "id": n}
def client_event(n): return {"op": "tutorial_ui", "kind": "client_event", "id": n}
def close_html(): return {"op": "tutorial_ui", "kind": "close_html"}
def radar(x, y, z): return {"op": "add_radar", "x": x, "y": y, "z": z}
def set_var(k, v, quest=None):
    op = {"op": "set", "key": k, "value": str(v)}
    if quest is not None:
        op["quest"] = quest
    return op
def timer(name, ms): return {"op": "start_timer", "name": name, "delayMs": ms}
def cancel(name): return {"op": "cancel_timer", "name": name}
def give(i, c=1): return {"op": "give_item", "itemId": i, "count": c}
def take(i, c=1): return {"op": "take_item", "itemId": i, "count": c}


def page(name):
    """Mobius qs.showTutorialHTML(name): the page ships beside quest.json under its original name."""
    tutorial_pages.add(name)
    return {"op": "tutorial_ui", "kind": "show_html", "htmlFile": name}


def exact(var, n):
    """Mobius ``getInt(var) == n`` as an integer window [n, n+1)."""
    return {var: n}, {var: n + 1}


# ---- Q00255_Tutorial -------------------------------------------------------------------------------------------
q255_rows: list[dict] = []


def tut(event, ops, *, var_eq=None, var_below=None, **gates):
    row = {"npcId": 0, "hook": "event", "event": event, "when": "started"}
    at_least, below = {}, {}
    for k, v in (var_eq or {}).items():
        lo, hi = exact(k, v)
        at_least.update(lo)
        below.update(hi)
    below.update(var_below or {})
    if at_least:
        row["varAtLeast"] = at_least
    if below:
        row["varBelow"] = below
    row.update(gates)
    row["ops"] = ops
    q255_rows.append(row)


# UC: enter world, level < 6 and onlyone == 0, switch (ucMemo).
UC = {"maxLevel": 5}
tut("UC", [set_var("ucMemo", 0), timer("QT", 10000), set_var("Ex", -2)], var_eq={"ucMemo": 0}, var_below={"onlyone": 1}, **UC)
tut("UC", [qm(1), voice("tutorial_voice_006"), sound()], var_eq={"ucMemo": 1}, var_below={"onlyone": 1}, **UC)
tut("UC", [qm(3), sound()], var_eq={"ucMemo": 2, "Ex": 2}, var_below={"onlyone": 1}, **UC)
tut("UC", [qm(5), sound()], var_eq={"ucMemo": 2}, var_below={"onlyone": 1}, hasItem=BLUE_GEM, **UC)
tut("UC", [sound()], var_eq={"ucMemo": 2}, var_below={"onlyone": 1}, **UC)
tut("UC", [qm(12), sound(), client_event(0)], var_eq={"ucMemo": 3}, var_below={"onlyone": 1}, **UC)

# QT: the quest timer.
for cls, (v, html) in QTEXMTWO.items():
    tut("QT", [voice(v), set_var("Ex", -3), cancel("QT"), timer("QT", 30000), page(html)], var_eq={"Ex": -2}, classes=[cls])
# A class outside QTEXMTWO plays an empty voice in Mobius; the state still moves on.
tut("QT", [set_var("Ex", -3), cancel("QT"), timer("QT", 30000)], var_eq={"Ex": -2})
tut("QT", [voice("tutorial_voice_002"), set_var("Ex", 0)], var_eq={"Ex": -3})
tut("QT", [voice("tutorial_voice_008"), set_var("Ex", -5)], var_eq={"Ex": -4})

# TE: tutorial page links (closing / paging).
tut("TE0", [close_html()])
tut("TE1", [close_html(), voice("tutorial_voice_006"), qm(1), sound(), timer("QT", 30000), set_var("Ex", -4)])
tut("TE2", [voice("tutorial_voice_003"), client_event(1), set_var("Ex", -5), page("tutorial_02.htm")])
tut("TE3", [client_event(2), page("tutorial_03.htm")])
tut("TE5", [client_event(8), page("tutorial_05.htm")])
tut("TE7", [client_event(0), page("tutorial_100.htm")])
tut("TE8", [client_event(0), page("tutorial_101.htm")])
tut("TE10", [client_event(0), page("tutorial_103.htm")])
tut("TE12", [close_html()])
for cls, html in TCLb.items():
    tut("TE23", [page(html)], classes=[cls])
for cls, html in TCLc.items():
    tut("TE24", [page(html)], classes=[cls])
tut("TE25", [page("tutorial_22cc.htm")])
for cls, html in TCLa.items():
    tut("TE26", [page(html)], classes=[cls])
tut("TE27", [page("tutorial_29.htm")])
tut("TE28", [page("tutorial_28.htm")])

# CE: client events (and the server-side ones: CE30 death, CE40 level-up, CE45 low HP, CE<itemId> pickup).
tut("CE1", [voice("tutorial_voice_004"), sound(), client_event(2), page("tutorial_03.htm")], maxLevel=5)
tut("CE2", [voice("tutorial_voice_005"), sound(), client_event(8), page("tutorial_05.htm")], maxLevel=5)
for cls, (html, x, y, z) in CEEa.items():
    tut("CE8", [sound(), radar(x, y, z), voice("tutorial_voice_007"), set_var("ucMemo", 1), set_var("Ex", -5), page(html)],
        maxLevel=5, classes=[cls])
tut("CE30", [voice("tutorial_voice_016"), sound(), set_var("Die", 1), qm(8), client_event(0)], maxLevel=9, var_below={"Die": 1})
tut("CE800000", [voice("tutorial_voice_018"), sound(), set_var("sit", 1), client_event(0), page("tutorial_21z.htm")],
    maxLevel=5, var_below={"sit": 1})
L5 = [voice("tutorial_voice_014"), qm(9), sound(), set_var("lvl", 5)]
tut("CE40", L5, minLevel=5, maxLevel=5, var_below={"lvl": 5}, isMage=False)
tut("CE40", L5, minLevel=5, maxLevel=5, classes=[49])
tut("CE40", [voice("tutorial_voice_020"), sound(), qm(24), set_var("lvl", 6)], minLevel=6, maxLevel=6,
    var_below={"lvl": 6}, classes=BASE_CLASSES)
tut("CE40", [voice("tutorial_voice_019"), sound(), set_var("lvl", 7), qm(11)], minLevel=7, maxLevel=7,
    var_below={"lvl": 7}, classes=NON_ORC_MAGE_BASE)
tut("CE40", [sound(), set_var("lvl", 15), qm(33)], minLevel=15, maxLevel=15, var_below={"lvl": 15})
tut("CE40", [sound(), set_var("lvl", 19), qm(35)], minLevel=19, maxLevel=19, var_below={"lvl": 19}, classes=BASE_CLASSES)
tut("CE40", [sound(), set_var("lvl", 35), qm(34)], minLevel=35, maxLevel=35, var_below={"lvl": 35}, classes=FIRST_CLASSES)
tut("CE45", [voice("tutorial_voice_017"), sound(), set_var("HP", 1), qm(10), client_event(800000)], maxLevel=9, var_below={"HP": 1})
tut("CE57", [voice("tutorial_voice_012"), sound(), set_var("Adena", 1), qm(23)], maxLevel=5, var_below={"Adena": 1})
tut(f"CE{BLUE_GEM}", [voice("tutorial_voice_013"), sound(), set_var("Gemstone", 1), qm(5)], maxLevel=5, var_below={"Gemstone": 1})
tut("CE1048576", [qm(5), voice("tutorial_voice_013"), sound()], maxLevel=5)

# QM: question mark clicked.
for cls, (html, x, y, z) in CEEa.items():
    tut("QM1", [voice("tutorial_voice_007"), set_var("Ex", -5), radar(x, y, z), page(html)], classes=[cls])
# Mobius QM1 (Q00255_Tutorial.java:558-580) calls addRadar unconditionally after the table walk, so a class outside
# CEEa still gets a marker — at the all-zero point the loop left behind. Only the voice, Ex and page differ.
tut("QM1", [voice("tutorial_voice_007"), set_var("Ex", -5), radar(0, 0, 0)])
tut("QM3", [client_event(1048576), page("tutorial_09.htm")])
for cls, (_, x, y, z) in CEEa.items():
    tut("QM5", [radar(x, y, z), page("tutorial_11.htm")], classes=[cls])
# Same unconditional addRadar for QM5 (Q00255_Tutorial.java:583-600): outside CEEa the marker is (0, 0, 0).
tut("QM5", [radar(0, 0, 0), page("tutorial_11.htm")])
tut("QM7", [set_var("ucMemo", 3), page("tutorial_15.htm")])
tut("QM8", [page("tutorial_18.htm")])
for n in (9, 11):
    for cls, (html, x, y, z) in QMCa.items():
        tut(f"QM{n}", [radar(x, y, z), page(html)], classes=[cls])
tut("QM10", [page("tutorial_19.htm")])
tut("QM12", [set_var("ucMemo", 4), page("tutorial_15.htm")])
tut("QM17", [page("tutorial_30.htm")])
tut("QM23", [page("tutorial_24.htm")])
for cls, html in QMCb.items():
    tut("QM24", [page(html)], classes=[cls])
tut("QM26", [page("tutorial_newbie004a.htm")], classes=[49])
tut("QM26", [page("tutorial_newbie004b.htm")], isMage=True)
tut("QM26", [page("tutorial_newbie004a.htm")])
tut("QM33", [page("tutorial_27.htm")])
tut("QM34", [page("tutorial_28.htm")])
for cls, html in QMCc.items():
    tut("QM35", [page(html)], classes=[cls])

for row in q255_rows:
    row["html"] = ""

# ---- Q00999_T0Tutorial -----------------------------------------------------------------------------------------
TUT = {"requiresQuest": Q255, "requiresQuestPhase": "started"}


def h999(name: str) -> str:
    """One Q00999 dialog page in the canonical CT0 ``Script`` link form.

    The loader accepts exactly one spelling, ``bypass -h Script <script> <event>``. The pinned CT0 checkout stores
    these pages with ``bypass -h Quest <script> <event>`` instead (a ``Script``'s page naming its handler
    ``Quest``), so that single spelling is folded into the canonical one here, at the one place this pack is
    generated, before the page is converted. Any other bypass spelling throws, naming the file and the links.

    The conversion itself reuses the loader's own patterns (``questio.SCRIPT_EVENT_LINK`` /
    ``questio.SCRIPT_QUEST_LINK``) verbatim, so this generator cannot drift from what the loader means.
    """
    path = _script_page_path(name)
    text = _canonical_script_links(path, path.read_text(encoding="utf-8").strip())
    text = re.sub(questio.SCRIPT_EVENT_LINK.format(script=re.escape(SCRIPT_999)),
                  lambda m: f"quest_event:{Q999}:{m.group(1)}", text)
    text = questio.SCRIPT_QUEST_LINK.sub('action="bypass -h npc_%objectId%_Quest"', text)
    stray = re.findall(r'action="bypass(?! -h npc_%objectId%_Quest")[^"]*"', text)
    if stray:
        raise SystemExit(f"{path}: unported Script links {stray}")
    return text


def _script_page_path(name: str) -> pathlib.Path:
    """The one Q00999 dialog file for ``name``; a name the pinned tree does not have is an error."""
    for root in questio.MOBIUS_QUEST_ROOT_CANDIDATES:
        for path in questio._mobius_html_candidates(root / SCRIPT_999, name):
            if path.is_file():
                return path
    raise SystemExit(f"{SCRIPT_999}: missing html {name}")


def _canonical_script_links(path: pathlib.Path, text: str) -> str:
    """Fold the pinned checkout's ``-h Quest <script> <event>`` spelling into the canonical ``-h Script ...``.

    Only the self-event link is allowed to differ: it carries this exact script name and a numeric event, which is
    what ``mobius_script_html`` requires in the canonical form. Every other ``bypass`` shape is a spelling this pack
    has never seen, so it throws with the file and the leftover links instead of guessing.
    """
    self_event = rf'action="bypass -h Quest {re.escape(SCRIPT_999)} ([A-Za-z0-9_\-]+)"'
    text = re.sub(self_event, rf'action="bypass -h Script {SCRIPT_999} \1"', text)
    stray = [link for link in re.findall(r'action="bypass[^"]*"', text)
             if "npc_%objectId%_Quest" not in link and f"Script {SCRIPT_999}" not in link]
    if stray:
        raise SystemExit(f"{path}: unknown Script bypass spelling {stray}")
    return text


def ex(at_least=None, below=None):
    out = dict(TUT)
    if at_least is not None:
        out["requiresVarAtLeast"] = {"Ex": at_least}
    if below is not None:
        out["requiresVarBelow"] = {"Ex": below}
    return out


q999_rows: list[dict] = []


def row999(npc, hook, html, ops=None, when="present", event=None, **gates):
    row = {"npcId": npc, "hook": hook, "when": when}
    if event:
        row["event"] = event
    row.update(gates)
    row["html"] = html
    if ops:
        row["ops"] = ops
    q999_rows.append(row)


# Event map: html, radar, item, (classId1, gift1, count1), (classId2, gift2, count2).
EVENTS = {
    "30008_02": ("30008-03.htm", (-84058, 243239, -3730), REC_01, (0x00, SS, 200), (0x00, 0, 0)),
    "30008_04": ("30008-04.htm", (-84058, 243239, -3730), 0, (0x00, 0, 0), (0x00, 0, 0)),
    "30017_02": ("30017-03.htm", (-84058, 243239, -3730), REC_02, (0x0a, SPS, 100), (0x00, 0, 0)),
    "30017_04": ("30017-04.htm", (-84058, 243239, -3730), 0, (0x0a, 0, 0), (0x00, 0, 0)),
    "30370_02": ("30370-03.htm", (45491, 48359, -3086), LEAF, (0x19, SPS, 100), (0x12, SS, 200)),
    "30370_04": ("30370-04.htm", (45491, 48359, -3086), 0, (0x19, 0, 0), (0x12, 0, 0)),
    "30129_02": ("30129-03.htm", (12116, 16666, -4610), BLOOD, (0x26, SPS, 100), (0x1f, SS, 200)),
    "30129_04": ("30129-04.htm", (12116, 16666, -4610), 0, (0x26, 0, 0), (0x1f, 0, 0)),
    "30528_02": ("30528-03.htm", (115642, -178046, -941), LICENSE, (0x35, SS, 200), (0x00, 0, 0)),
    "30528_04": ("30528-04.htm", (115642, -178046, -941), 0, (0x35, 0, 0), (0x00, 0, 0)),
    "30573_02": ("30573-03.htm", (-45067, -113549, -235), VOUCHER, (0x31, SPS, 100), (0x2c, SS, 200)),
    "30573_04": ("30573-04.htm", (-45067, -113549, -235), 0, (0x31, 0, 0), (0x2c, 0, 0)),
}

# Talks: npcId → race, files, npcType (0 Grand Master, 1 Newbie Helper), item. Only the NPCs the script registers.
TALKS = {
    30017: (0, ["30017-01.htm", "30017-02.htm", "30017-04.htm"], 0, 0),
    30008: (0, ["30008-01.htm", "30008-02.htm", "30008-04.htm"], 0, 0),
    30370: (1, ["30370-01.htm", "30370-02.htm", "30370-04.htm"], 0, 0),
    30129: (2, ["30129-01.htm", "30129-02.htm", "30129-04.htm"], 0, 0),
    30573: (3, ["30573-01.htm", "30573-02.htm", "30573-04.htm"], 0, 0),
    30528: (4, ["30528-01.htm", "30528-02.htm", "30528-04.htm"], 0, 0),
    30019: (0, ["30131-01.htm", "", "30019-03a.htm", "30019-04.htm"], 1, REC_02),
    30009: (0, ["30530-01.htm", "30009-03.htm", "", "30009-04.htm"], 1, REC_01),
    30400: (1, ["30131-01.htm", "30400-03.htm", "30400-03a.htm", "30400-04.htm"], 1, LEAF),
    30401: (1, ["30131-01.htm", "30400-03.htm", "30400-03a.htm", "30400-04.htm"], 1, LEAF),
    30402: (1, ["30131-01.htm", "30400-03.htm", "30400-03a.htm", "30400-04.htm"], 1, LEAF),
    30403: (1, ["30131-01.htm", "30400-03.htm", "30400-03a.htm", "30400-04.htm"], 1, LEAF),
    30131: (2, ["30131-01.htm", "30131-03.htm", "30131-03a.htm", "30131-04.htm"], 1, BLOOD),
    30404: (2, ["30131-01.htm", "30131-03.htm", "30131-03a.htm", "30131-04.htm"], 1, BLOOD),
    30575: (3, ["30575-01.htm", "30575-03.htm", "30575-03a.htm", "30575-04.htm"], 1, VOUCHER),
    30530: (4, ["30530-01.htm", "30530-03.htm", "", "30530-04.htm"], 1, LICENSE),
}
ONLY_WARRIORS = "<html><body>I`m sorry. I only help warriors. Please go to another Newbie Helper who may assist you.</body></html>"
ONLY_MYSTICS = "<html><body>I`m sorry. I only help mystics. Please go to another Newbie Helper who may assist you.</body></html>"
CREATE = {"op": "create"}

for npc, (race, files, npc_type, item) in TALKS.items():
    first = lambda html, ops=None, **g: row999(npc, "first_talk", html, [CREATE] + (ops or []), when="any", **g)
    if npc_type == 1:
        # (level >= 10 || onlyone != 0) && Newbie Helper → 30575-05.
        first(h999("30575-05.htm"), minLevel=10, **TUT)
        first(h999("30575-05.htm"), varAtLeast={"onlyone": 1}, **TUT)
    young = {"maxLevel": 9, "races": [race], "varBelow": {"onlyone": 1}}
    if npc_type == 1:
        start = [set_var("Ex", 0, Q255), timer("TimerEx_NewbieHelper", 30000), set_var("step", 1), {"op": "start"}]
        step0 = {"varBelow": {"onlyone": 1, "step": 1}}
        first(h999(files[0]), start, isMage=True, **{**young, **step0}, **ex(below=0))
        first(h999("30530-01.htm"), start, isMage=False, **{**young, **step0}, **ex(below=0))
        step1 = {"varAtLeast": {"step": 1}, "varBelow": {"onlyone": 1, "step": 2}, "lacksItems": [item]}
        gem = [{"op": "take_all", "items": [BLUE_GEM]}, give(item), set_var("step", 2), set_var("Ex", 3, Q255),
               timer("TimerEx_NewbieHelper", 30000), set_var("ucMemo", 3, Q255)]
        first(h999(files[2]) if files[2] else ONLY_WARRIORS, gem + [voice("tutorial_voice_027"), give(SPS, 100)],
              isMage=True, hasItem=BLUE_GEM, **{**young, **step1}, **ex(below=3))
        first(h999(files[1]) if files[1] else ONLY_MYSTICS, gem + [voice("tutorial_voice_026"), give(SS, 200)],
              isMage=False, hasItem=BLUE_GEM, **{**young, **step1}, **ex(below=3))
        if race == 3:
            first(h999("30575-02.htm"), isMage=True, **{**young, **step1}, **ex(below=3))
        else:
            first(h999("30131-02.htm"), isMage=True, **{**young, **step1}, **ex(below=3))
        first(h999("30530-02.htm"), isMage=False, **{**young, **step1}, **ex(below=3))
        first(h999(files[3]), **{**young, "varAtLeast": {"step": 2}, "varBelow": {"onlyone": 1, "step": 3}}, **TUT)
        first(h999(files[0]), **young, **TUT)
    else:
        first(h999(files[1]), **{**young, "varAtLeast": {"step": 2}, "varBelow": {"onlyone": 1, "step": 3}}, **TUT)
        first(h999(files[2]), **{**young, "varAtLeast": {"step": 3}, "varBelow": {"onlyone": 1, "step": 4}}, **TUT)
        first(h999(files[0]), **young, **TUT)
        # else if (step == 4 && level < 10) → <npc>-04 (only a Grand Master reaches it: a helper took the first branch).
        first(h999(f"{npc}-04.htm"), maxLevel=9, varAtLeast={"step": 4}, varBelow={"step": 5}, **TUT)
    # Nothing matched: npc.showChatWindow(player).
    first("")

for event, (html, (rx, ry, rz), item, (c1, g1, n1), (c2, g2, n2)) in EVENTS.items():
    npc = int(event.split("_")[0])
    page_html = h999(html)
    if item:
        for ex_gate, ex_ops in ((ex(below=4), [set_var("Ex", 4, Q255)]), (ex(at_least=4), [])):
            head = [radar(rx, ry, rz), {"op": "give_exp_sp", "exp": 0, "sp": 50}, timer("TimerEx_GrandMaster", 60000),
                    take(item), set_var("step", 3)] + ex_ops
            tail = [set_var("step", 4), set_var("onlyone", 1)]
            gate = {"hasItem": item, "varBelow": {"onlyone": 1}, **ex_gate}
            row999(npc, "event", page_html, head + [give(g1, n1), voice("tutorial_voice_027" if g1 == SPS else "tutorial_voice_026")] + tail,
                   event=event, classes=[c1], **gate)
            if g2:
                row999(npc, "event", page_html, head + [give(g2, n2), voice("tutorial_voice_026")] + tail,
                       event=event, classes=[c2], **gate)
            row999(npc, "event", page_html, head + tail, event=event, **gate)
    row999(npc, "event", page_html, [radar(rx, ry, rz)], event=event, **TUT)

# Quest timers (npcId 0).
row999(0, "event", "", [voice("tutorial_voice_009b"), set_var("Ex", 1, Q255)], event="TimerEx_NewbieHelper", isMage=True, **ex(0, 1))
row999(0, "event", "", [voice("tutorial_voice_009a"), set_var("Ex", 1, Q255)], event="TimerEx_NewbieHelper", **ex(0, 1))
row999(0, "event", "", [voice("tutorial_voice_010a"), set_var("Ex", 4, Q255)], event="TimerEx_NewbieHelper", **ex(3, 4))
row999(0, "event", "", [qm(7), sound(), voice("tutorial_voice_025")], event="TimerEx_GrandMaster", **ex(at_least=4))

# onKill 18342 / 20001: Ex <= 1 → voice, QM3, Ex 2; else Ex == 2 without a gem → the gem drops at the mob.
for mob in (18342, 20001):
    row999(mob, "kill", "", [voice("tutorial_voice_011"), qm(3), set_var("Ex", 2, Q255)], **ex(below=2))
    row999(mob, "kill", "", [{"op": "npc_drop", "itemId": BLUE_GEM, "count": 1}, sound(), set_var("step", 1)],
           lacksItems=[BLUE_GEM], **ex(2, 3))

# ---- NewbieHelper (Newbie Guides) ------------------------------------------------------------------------------
GUIDES = (30598, 30599, 30600, 30601, 30602)
q256_rows: list[dict] = []
guide_gate = {"maxLevel": 17, **TUT, "requiresVarAtLeast": {"Ex": 4}, "requiresVarBelow": {"Ex": 5}}
tail256 = [give(TOKEN, 12), give(SCROLL, 2), {"op": "start"}, {"op": "complete"}]
for npc in GUIDES:
    q256_rows.append({"npcId": npc, "hook": "first_talk", "when": "absent", "classes": NON_ORC_MAGE_BASE, **guide_gate,
                      "html": "", "ops": [CREATE, voice("tutorial_voice_027"), give(SPS, 100)] + tail256})
    q256_rows.append({"npcId": npc, "hook": "first_talk", "when": "absent", **guide_gate,
                      "html": "", "ops": [CREATE, voice("tutorial_voice_026"), give(SS, 200)] + tail256})

# ---- write -----------------------------------------------------------------------------------------------------
# Tutorial pages ship byte for byte from the vendored Mobius snapshot (the tree this pack was committed from, equal
# to upstream Mobius). The local ``ref/`` checkout is a second, diverging copy of the same pages and is deliberately
# not a source here; unifying the two is tracked separately.
PAGE_SOURCE_ROOTS = (questio.VENDORED_MOBIUS_QUEST_DIALOGS,)


def copy_page(src: pathlib.Path, dst: pathlib.Path) -> None:
    """Copy a Mobius tutorial page from the vendored snapshot, byte for byte (line endings included).

    The vendored snapshot is the tree this pack was committed from and it matches upstream Mobius (all 106 Q255
    pages). The local ``ref/`` checkout is a second, diverging copy of the same pages, so it must not decide the
    bytes of the pack: a page is taken from the snapshot, and a missing page throws instead of falling back.
    """
    dst.write_bytes(src.read_bytes())


quests = [
    {"id": Q255, "name": "Tutorial", "hidden": True, "repeatable": False, "abortable": False, "questItems": [],
     "dialogs": q255_rows},
    {"id": Q999, "name": "T0 Tutorial", "hidden": True, "repeatable": False, "abortable": False,
     "questItems": [BLUE_GEM, REC_01, REC_02, LEAF, BLOOD, LICENSE, VOUCHER], "dialogs": q999_rows},
    {"id": Q256, "name": "Newbie Helper", "hidden": True, "repeatable": False, "abortable": False, "questItems": [],
     "dialogs": q256_rows},
]
for quest in quests:
    folder = questio.upsert_quest(quest)
    if quest["id"] == Q255:
        for name in sorted(tutorial_pages):
            src = next((root / SCRIPT_255 / name for root in PAGE_SOURCE_ROOTS
                        if (root / SCRIPT_255 / name).is_file()), None)
            if src is None:
                raise SystemExit(f"{SCRIPT_255}: missing tutorial page {name}")
            copy_page(src, folder / name)
    print(f"quest {quest['id']}: {len(quest['dialogs'])} dialogs -> {folder.relative_to(ROOT)}")
print(f"tutorial pages: {len(tutorial_pages)}")

#!/usr/bin/env python3
"""Hand-parity Mobius Q11–Q18 (Goddard/Rune delivery + altar chain), issues #808/#810.

  Q11 Secret Meeting With Ketra Orcs   — Cadmon → Leon → Wahkan, munitions box
  Q12 Secret Meeting With Varka Silenos — Cadmon → Helmut → Naran Ashanuk
  Q13 Parcel Delivery                  — Fundin → Vulcan package (adena via ledger op)
  Q14 Whereabouts of the Archaeologist — Liesel → Ghost of Adventurer letter
  Q15 Sweet Whispers                   — Vladimir → Mysterious Necro → Hierarch
  Q16 The Coming Darkness              — Hierarch + 5 evil altars, seal crystals
  Q17 Light and Darkness               — Hierarch + 4 saint altars, blood of saint
  Q18 Meeting with the Golden Ram      — Donal → Daisy → Abercrombie supply box

Auto-port guesses replaced by Mobius values (Q11/Q12 exp 79761, Q13 adena 82656, …);
events bound to the NPC that actually fires them. Q16/Q17 no-item quit uses the
shared `exit` op (Mobius st.exitQuest(true)).

After: python3 scripts/gen_quests_11_18_delivery.py
       python3 scripts/gen_drop_items.py .cache/l2j-mobius/L2J_Mobius_CT_0_Interlude/dist/game/data/stats/items
       python3 tools/quest_status.py --mobius .cache/l2j-mobius/L2J_Mobius_CT_0_Interlude
"""
from __future__ import annotations

import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
import questio

QROOT = questio.mobius_quest_root()

give = lambda i, c=1: {"op": "give_item", "itemId": i, "count": c}
take = lambda i, c=1: {"op": "take_item", "itemId": i, "count": c}
take_all = lambda *ids: {"op": "take_all", "items": list(ids)}
cond = lambda c: {"op": "set_cond", "cond": c}
adena = lambda n: {"op": "give_adena", "count": n}
exp_sp = lambda e, s: {"op": "give_exp_sp", "exp": e, "sp": s}
DONE = {"op": "complete"}
EXIT = {"op": "exit"}
START = [{"op": "create"}, {"op": "start"}]


def rewards(script: str, event: str | None = None) -> list[dict]:
    """The pack ops of one Mobius turn-in reward, read from the pinned Java.

    Delivery quests call ``giveAdena`` and ``addExpAndSp`` on the same page; the pack op list must carry both, in
    Mobius source order, or the golden (which replays the script) reports the divergence. The generator never types
    a number.

    ``event`` names the page whose ``case`` block holds the reward (``onAdvEvent`` turn-ins). Without it the reward
    is paid from ``onTalk``: then the script must have exactly one reward site, so "the only place this script pays"
    is a fact about the script and not a guess. Two sites and no page raises.
    """
    calls = questio.mobius_quest_rewards(script, event) if event is not None else questio.mobius_quest_rewards(script)
    if event is None:
        sites: list[list[dict]] = []
        for call in calls:
            if sites and call["line"] - sites[-1][-1]["line"] <= 1:
                sites[-1].append(call)
            else:
                sites.append([call])
        if len(sites) != 1:
            raise ValueError(
                f"Mobius script {script} pays at {len(sites)} separate places (lines "
                + ", ".join(str(site[0]['line']) for site in sites)
                + "); name the turn-in page so the reward is the right one")
        calls = sites[0]
    out = []
    for call in calls:
        if call["kind"] == "adena":
            out.append({"op": "give_adena", "count": call["amount"]})
        elif call["kind"] == "exp_sp":
            out.append({"op": "give_exp_sp", "exp": call["exp"], "sp": call["sp"]})
        else:
            out.append({"op": "give_item", "itemId": call["itemId"], "count": call["count"]})
    return out


def html_loader(script: str, qid: int):
    def html(name: str) -> str:
        return questio.mobius_quest_html(QROOT, script, qid, name)

    def d(npc, hook, page, when="started", ops=None, event=None, raw=None, **gates):
        row = {"npcId": npc, "hook": hook, "when": when}
        if event:
            row["event"] = event
        row.update(gates)
        row["html"] = raw if raw is not None else html(page)
        if ops:
            row["ops"] = ops
        return row

    return d


def secret_meeting(qid: int, script: str, name: str, mid_npc: int, end_npc: int, box: int) -> dict:
    """Q11/Q12 shared flow: Cadmon 31296 → courier → faction contact; rewards read from the Mobius page.

    Mobius Q00011/Q00012 ``onTalk``: Cadmon serves 31296-01.htm at 74+ and 31296-02.html below, the
    ``31296-03.html`` bypass starts the quest, the courier's ``<npc>-02.html`` bypass sets cond 2 and hands the
    box over, and the faction contact's ``<npc>-02.html`` pays out from cond 2 while the box is held.
    """
    d = html_loader(script, qid)
    CADMON = 31296
    dialogs = [
        d(CADMON, "talk", "31296-02.html", when="absent", maxLevel=73),
        d(CADMON, "talk", "31296-01.htm", when="absent", minLevel=74),
        d(CADMON, "event", "31296-03.html", when="absent", event="31296-03", minLevel=74, ops=START + [cond(1)]),
        d(CADMON, "talk", "31296-04.html", cond=1),
        d(mid_npc, "talk", f"{mid_npc}-01.html", cond=1),
        d(mid_npc, "event", f"{mid_npc}-02.html", when="present", event=f"{mid_npc}-02", cond=1,
          ops=[give(box), cond(2)]),
        d(mid_npc, "talk", f"{mid_npc}-03.html", cond=2),
        d(end_npc, "talk", f"{end_npc}-01.html", cond=2, hasItem=box),
        d(
            end_npc,
            "event",
            f"{end_npc}-02.html",
            when="present",
            event=f"{end_npc}-02",
            cond=2,
            hasItem=box,
            ops=[take(box), *rewards(script, f"{end_npc}-02.html"), DONE],
        ),
    ]
    return {"id": qid, "name": name, "repeatable": False, "abortable": True,
            "questItems": [box], "dialogs": dialogs}


def q13() -> dict:
    Q, d = 13, html_loader("Q00013_ParcelDelivery", 13)
    FUNDIN, VULCAN, PACKAGE = 31274, 31539, 7263
    dialogs = [
        # Mobius Q00013 onTalk CREATED: level picks the page (31274-00.htm at 74+, 31274-01.html below); the only
        # bypass that starts the quest is the 31274-02.html case of onAdvEvent, which is also the cond-1 reminder.
        d(FUNDIN, "talk", "31274-01.html", when="absent", maxLevel=73),
        d(FUNDIN, "talk", "31274-00.htm", when="absent", minLevel=74),
        d(FUNDIN, "event", "31274-02.html", when="absent", event="31274-02", minLevel=74,
          ops=START + [give(PACKAGE), cond(1)]),
        d(FUNDIN, "talk", "31274-02.html", cond=1),
        d(VULCAN, "talk", "31539-00.html", cond=1, hasItem=PACKAGE),
        d(VULCAN, "event", "31539-01.html", when="present", event="31539-01", cond=1, hasItem=PACKAGE,
          ops=[take(PACKAGE), *rewards("Q00013_ParcelDelivery", "31539-01.html"), DONE]),
        d(VULCAN, "talk", "31539-02.html", cond=1, lacksItems=[PACKAGE]),
    ]
    return {"id": Q, "name": "Parcel Delivery", "repeatable": False, "abortable": True,
            "questItems": [PACKAGE], "dialogs": dialogs}


def q14() -> dict:
    Q, d = 14, html_loader("Q00014_WhereaboutsOfTheArchaeologist", 14)
    LIESEL, GHOST, LETTER = 31263, 31538, 7253
    dialogs = [
        # Mobius Q00014 onTalk CREATED: 31263-00.htm at 74+, 31263-01.html below; the quest starts on the
        # 31263-02.html bypass, which onTalk also serves as the cond-1 reminder.
        d(LIESEL, "talk", "31263-01.html", when="absent", maxLevel=73),
        d(LIESEL, "talk", "31263-00.htm", when="absent", minLevel=74),
        d(LIESEL, "event", "31263-02.html", when="absent", event="31263-02", minLevel=74,
          ops=START + [give(LETTER), cond(1)]),
        d(LIESEL, "talk", "31263-02.html", cond=1),
        d(GHOST, "talk", "31538-00.html", cond=1, hasItem=LETTER),
        d(GHOST, "event", "31538-01.html", when="present", event="31538-01", cond=1, hasItem=LETTER,
          ops=[take(LETTER), *rewards("Q00014_WhereaboutsOfTheArchaeologist", "31538-01.html"), DONE]),
    ]
    return {"id": Q, "name": "Whereabouts of the Archaeologist", "repeatable": False, "abortable": True,
            "questItems": [LETTER], "dialogs": dialogs}


def q15() -> dict:
    Q, d = 15, html_loader("Q00015_SweetWhispers", 15)
    VLADIMIR, HIERARCH, NECRO = 31302, 31517, 31518
    dialogs = [
        # Mobius Q00015 onTalk CREATED: 31302-00.htm at 60+, 31302-00a.html below; the quest starts on the
        # 31302-01.html bypass. onAdvEvent echoes the page for every accepted case (``htmltext = event``).
        d(VLADIMIR, "talk", "31302-00a.html", when="absent", maxLevel=59),
        d(VLADIMIR, "talk", "31302-00.htm", when="absent", minLevel=60),
        d(VLADIMIR, "event", "31302-01.html", when="absent", event="31302-01", minLevel=60, ops=START + [cond(1)]),
        d(VLADIMIR, "talk", "31302-01a.html", cond=1),
        d(NECRO, "talk", "31518-00.html", cond=1),
        d(NECRO, "event", "31518-01.html", when="present", event="31518-01", cond=1, ops=[cond(2)]),
        d(NECRO, "talk", "31518-01a.html", cond=2),
        d(HIERARCH, "talk", "31517-00.html", cond=2),
        d(HIERARCH, "event", "31517-01.html", when="present", event="31517-01", cond=2,
          ops=[*rewards("Q00015_SweetWhispers", "31517-01.html"), DONE]),
    ]
    return {"id": Q, "name": "Sweet Whispers", "repeatable": False, "abortable": True,
            "questItems": [], "dialogs": dialogs}


def q16() -> dict:
    Q, d = 16, html_loader("Q00016_TheComingDarkness", 16)
    HIERARCH, CRYSTAL = 31517, 7167
    ALTARS = (31512, 31513, 31514, 31515, 31516)
    dialogs = [
        # Mobius Q00016 onTalk CREATED: 31517-00.htm at 62+, 31517-05.html below. 31517-00.htm's only link is the
        # 31517-01.htm bypass, which onAdvEvent echoes (no case for it) and whose own link starts the quest.
        d(HIERARCH, "talk", "31517-05.html", when="absent", maxLevel=61),
        d(HIERARCH, "talk", "31517-00.htm", when="absent", minLevel=62),
        d(HIERARCH, "event", "31517-01.htm", when="absent", event="31517-01"),
        d(HIERARCH, "event", "31517-02.htm", when="absent", event="31517-02", minLevel=62,
          ops=START + [give(CRYSTAL, 5), cond(1)]),
        d(HIERARCH, "talk", "31517-02a.html", cond=1, maxCond=5),
        d(HIERARCH, "talk", "31517-03.html", cond=6,
          ops=[*rewards("Q00016_TheComingDarkness"), DONE]),
        d(HIERARCH, "talk", "31517-03.html", hasItem=CRYSTAL),
        d(HIERARCH, "talk", "31517-05.html", lacksItems=[CRYSTAL]),
    ]
    for altar_index, npc in enumerate(ALTARS, start=1):
        # Each altar's bypass is "<npc>-01.html" and only fires on its own step (<c>cond == npcId - 31511</c>).
        dialogs += [
            d(npc, "talk", f"{npc}-00.html", cond=altar_index, hasItem=CRYSTAL),
            d(npc, "event", f"{npc}-01.html", when="present", event=f"{npc}-01", cond=altar_index,
              hasItem=CRYSTAL, ops=[take(CRYSTAL), cond(altar_index + 1)]),
        ]
    return {"id": Q, "name": "The Coming Darkness", "repeatable": False, "abortable": True,
            "questItems": [CRYSTAL], "dialogs": dialogs}


def q17() -> dict:
    Q, d = 17, html_loader("Q00017_LightAndDarkness", 17)
    HIERARCH, BLOOD = 31517, 7168
    SAINTS = (31508, 31509, 31510, 31511)
    dialogs = [
        # Mobius Q00017 onTalk CREATED: 31517-00.htm only once Q15 Sweet Whispers is completed, otherwise
        # 31517-06.html ("finish Sweet Whispers first"); 31517-00.htm's link is the 31517-01.htm page, whose own
        # link is the 31517-02.html bypass that starts the quest and hands out four saint bloods.
        d(HIERARCH, "talk", "31517-00.htm", when="absent"),
        d(HIERARCH, "event", "31517-01.htm", when="absent", event="31517-01"),
        d(HIERARCH, "event", "31517-02.html", when="absent", event="31517-02", minLevel=61,
          ops=START + [give(BLOOD, 4), cond(1)]),
        d(HIERARCH, "talk", "31517-03.html", cond=5,
          ops=[*rewards("Q00017_LightAndDarkness"), DONE]),
        d(HIERARCH, "talk", "31517-04.html", cond=1, maxCond=4, lacksItems=[BLOOD]),
        d(HIERARCH, "talk", "31517-05.html", cond=1, maxCond=4, hasItem=BLOOD),
    ]
    for saint_index, npc in enumerate(SAINTS, start=1):
        # Each saint's bypass is "<npc>-02.html" and rewrites the page to "<npc>-01.html" on success
        # (<c>cond == npcId - 31507</c>); a saint behind the current step answers "<npc>-03.html".
        dialogs += [
            d(npc, "talk", f"{npc}-00.html", cond=saint_index, hasItem=BLOOD),
            d(npc, "talk", f"{npc}-02.html", cond=saint_index, lacksItems=[BLOOD]),
            d(npc, "talk", f"{npc}-03.html", minCond=saint_index + 1),
            d(npc, "event", f"{npc}-02.html", when="present", event=f"{npc}-02", cond=saint_index,
              hasItem=BLOOD, ops=[take(BLOOD), cond(saint_index + 1)]),
        ]
    return {"id": Q, "name": "Light and Darkness", "repeatable": False, "abortable": True,
            "questItems": [BLOOD], "dialogs": dialogs}


def q18() -> dict:
    Q, d = 18, html_loader("Q00018_MeetingWithTheGoldenRam", 18)
    DONAL, DAISY, ABERCROMBIE, BOX = 31314, 31315, 31555, 7245
    dialogs = [
        # Mobius Q00018 onTalk CREATED: 31314-02.html below 66, 31314-01.htm at 66+; the 31314-03.html bypass is
        # the accept link (and rewrites itself to 31314-02.html below 66).
        d(DONAL, "talk", "31314-02.html", when="absent", maxLevel=65),
        d(DONAL, "talk", "31314-01.htm", when="absent", minLevel=66),
        d(DONAL, "event", "31314-03.html", when="absent", event="31314-03", minLevel=66, ops=START + [cond(1)]),
        d(DONAL, "talk", "31314-04.html", cond=1),
        d(DAISY, "talk", "31315-01.html", cond=1),
        d(DAISY, "event", "31315-02.html", when="present", event="31315-02", cond=1, ops=[cond(2), give(BOX)]),
        d(DAISY, "talk", "31315-03.html", cond=2),
        d(ABERCROMBIE, "talk", "31555-01.html", cond=2, hasItem=BOX),
        d(ABERCROMBIE, "event", "31555-02.html", when="present", event="31555-02", cond=2, hasItem=BOX,
          ops=[take(BOX), *rewards("Q00018_MeetingWithTheGoldenRam", "31555-02.html"), DONE]),
    ]
    return {"id": Q, "name": "Meeting with the Golden Ram", "repeatable": False, "abortable": True,
            "questItems": [BOX], "dialogs": dialogs}


def main() -> None:
    questio.ensure_meta()
    quests = [
        secret_meeting(11, "Q00011_SecretMeetingWithKetraOrcs", "Secret Meeting With Ketra Orcs", 31256, 31371, 7231),
        secret_meeting(12, "Q00012_SecretMeetingWithVarkaSilenos", "Secret Meeting With Varka Silenos", 31258, 31378, 7232),
        q13(), q14(), q15(), q16(), q17(), q18(),
    ]
    for q in quests:
        questio.upsert_quest(q)
        print(f"upserted {q['id']} {q['name']} dialogs={len(q['dialogs'])}")


if __name__ == "__main__":
    main()

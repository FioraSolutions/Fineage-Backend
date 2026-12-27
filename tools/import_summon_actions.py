#!/usr/bin/env python3
"""Mobius CT0 Interlude RequestActionUse summon specials -> data/summon-actions.json.

Action ids and skill-name / hardcoded skill-id bindings come from
java/.../RequestActionUse.java. Per-NPC skill id+level come from NPC
<template> <parameters> <skill name="..."> rows. Hardcoded skill ids
(no NPC parameter) resolve through PetSkillData.xml.

Values are transcribed as data; behaviour lives in Fineage.Zone.
"""
from __future__ import annotations

import json
import os
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
CHRONICLE = "L2J_Mobius_CT_0_Interlude"

# RequestActionUse specials. skillName = NPC parameter; skillId = hardcoded (no NPC parameter).
# target: current | owner | doorOrFlag
ACTIONS = [
    {"actionId": 32, "owner": "servitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 36, "owner": "servitor", "kind": "skill", "skillName": "RangeDebuff", "target": "current"},
    {"actionId": 39, "owner": "servitor", "kind": "skill", "skillName": "RangeDD", "target": "current"},
    {"actionId": 41, "owner": "servitor", "kind": "skill", "skillId": 4230, "target": "doorOrFlag"},
    {"actionId": 42, "owner": "servitor", "kind": "skill", "skillName": "HealMagic", "target": "current"},
    {"actionId": 43, "owner": "servitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 44, "owner": "servitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 45, "owner": "servitor", "kind": "skill", "skillName": "HealMagic", "target": "owner"},
    {"actionId": 46, "owner": "servitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 47, "owner": "servitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 48, "owner": "servitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 1000, "owner": "servitor", "kind": "skill", "skillId": 4079, "target": "doorOrFlag"},
    {"actionId": 1003, "owner": "petOrServitor", "kind": "skill", "skillName": "PhysicalSpecial", "target": "current"},
    {"actionId": 1004, "owner": "petOrServitor", "kind": "skill", "skillName": "Buff", "target": "owner"},
    {"actionId": 1005, "owner": "petOrServitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 1006, "owner": "petOrServitor", "kind": "skill", "skillName": "Heal", "target": "owner"},
    {"actionId": 1007, "owner": "servitor", "kind": "skill", "skillName": "Buff1", "target": "owner"},
    {"actionId": 1008, "owner": "servitor", "kind": "skill", "skillName": "Buff2", "target": "owner"},
    {"actionId": 1009, "owner": "servitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 1010, "owner": "servitor", "kind": "skill", "skillName": "Buff1", "target": "owner"},
    {"actionId": 1011, "owner": "servitor", "kind": "skill", "skillName": "Buff2", "target": "owner"},
    {"actionId": 1012, "owner": "servitor", "kind": "skill", "skillName": "DDMagic", "target": "current"},
    {"actionId": 1013, "owner": "servitor", "kind": "skill", "skillName": "DeBuff1", "target": "current"},
    {"actionId": 1014, "owner": "servitor", "kind": "skill", "skillName": "DeBuff2", "target": "current"},
    {"actionId": 1015, "owner": "servitor", "kind": "skill", "skillName": "Heal", "target": "current"},
    {"actionId": 1016, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial1", "target": "current"},
    {"actionId": 1017, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial2", "target": "current"},
    {"actionId": 1031, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial1", "target": "current"},
    {"actionId": 1032, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial2", "target": "current"},
    {"actionId": 1033, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial3", "target": "current"},
    {"actionId": 1034, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial1", "target": "current"},
    {"actionId": 1035, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial2", "target": "current"},
    {"actionId": 1036, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial1", "target": "current"},
    {"actionId": 1037, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial2", "target": "current"},
    {"actionId": 1038, "owner": "servitor", "kind": "skill", "skillName": "PhysicalSpecial3", "target": "current"},
    {"actionId": 1039, "owner": "servitor", "kind": "skill", "skillId": 5110, "target": "current"},
    {"actionId": 1040, "owner": "servitor", "kind": "skill", "skillId": 5111, "target": "current"},
]


def mobius_root() -> pathlib.Path:
    if len(sys.argv) > 1:
        p = pathlib.Path(sys.argv[1]).resolve()
        return p if p.name == CHRONICLE else p / CHRONICLE
    env = os.environ.get("MOBIUS")
    candidates = []
    if env:
        candidates.append(pathlib.Path(env))
    candidates.extend([
        pathlib.Path("/tmp/mobius"),
        pathlib.Path("/workspace/mobius"),
        ROOT.parent / "mobius",
    ])
    for base in candidates:
        root = base if base.name == CHRONICLE else base / CHRONICLE
        if (root / "dist/game/data/stats/npcs").is_dir():
            return root
    raise SystemExit("Mobius CT0 datapack not found (pass the chronicle root or set MOBIUS).")


def summon_npc_ids() -> set[int]:
    ids: set[int] = set()
    summons = json.loads((ROOT / "data/summons.json").read_text(encoding="utf-8"))
    for skill in summons.get("summons") or []:
        for level in skill.get("levels") or []:
            ids.add(int(level["npcId"]))
    pets = json.loads((ROOT / "data/pets.json").read_text(encoding="utf-8"))
    for pet in pets.get("pets") or []:
        ids.add(int(pet["npcId"]))
    return ids


def npc_params(npc_dir: pathlib.Path, wanted: set[int]) -> dict[str, dict[str, list[int]]]:
    out: dict[str, dict[str, list[int]]] = {}
    for path in sorted(npc_dir.glob("*.xml")):
        text = path.read_text(encoding="utf-8")
        for m in re.finditer(r'<npc id="(\d+)".*?</npc>', text, re.S):
            npc_id = int(m.group(1))
            if npc_id not in wanted:
                continue
            rows = re.findall(r'<skill name="([^"]+)" id="(\d+)" level="(\d+)"', m.group(0))
            if not rows:
                continue
            out[str(npc_id)] = {name: [int(sid), int(lv)] for name, sid, lv in rows}
    return dict(sorted(out.items(), key=lambda kv: int(kv[0])))


def pet_skills(path: pathlib.Path, wanted: set[int]) -> dict[str, list[list[int]]]:
    text = path.read_text(encoding="utf-8")
    by_npc: dict[int, list[list[int]]] = {}
    for npc, skill, level in re.findall(
        r'<skill npcId="(\d+)" skillId="(\d+)" skillLevel="(\d+)"', text
    ):
        npc_id = int(npc)
        if npc_id not in wanted:
            continue
        by_npc.setdefault(npc_id, []).append([int(skill), int(level)])
    return {str(k): v for k, v in sorted(by_npc.items())}


def main() -> None:
    root = mobius_root()
    wanted = summon_npc_ids()
    params = npc_params(root / "dist/game/data/stats/npcs", wanted)
    skills = pet_skills(root / "dist/game/data/PetSkillData.xml", wanted)
    hardcoded = sorted({row["skillId"] for row in ACTIONS if "skillId" in row})
    no_param = [row["actionId"] for row in ACTIONS if "skillName" not in row]
    doc = {
        "reference": "Mobius CT0 Interlude RequestActionUse summon specials, NPC parameter skills, and PetSkillData.",
        "noNpcParameterActionIds": no_param,
        "hardcodedSkillIds": hardcoded,
        "actions": ACTIONS,
        "npcParams": params,
        "petSkills": skills,
    }
    dest = ROOT / "data/summon-actions.json"
    dest.write_text(json.dumps(doc, indent=1) + "\n", encoding="utf-8")
    print(len(ACTIONS), "actions,", len(params), "npc param rows,", len(skills), "PetSkillData npcs")
    print("no NPC parameter action ids:", no_param)


if __name__ == "__main__":
    main()

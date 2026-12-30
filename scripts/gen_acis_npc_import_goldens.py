#!/usr/bin/env python3
"""Emit data/acis-npc-import-goldens.json from pinned aCis XML + stat-bonuses (Mobius NPC fold).

Oracle: same algebra as tools/Fineage.MobiusDiff/java/MobiusFormulaDriver.java measureNpc().
"""
from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys_path = ROOT / "scripts" / "sync_npc_templates_from_acis.py"
# Reuse parser
import importlib.util

spec = importlib.util.spec_from_file_location("sync_npc", ROOT / "scripts" / "sync_npc_templates_from_acis.py")
sync_npc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(sync_npc)  # type: ignore

BONUSES = json.loads((ROOT / "data" / "stat-bonuses.json").read_text())["con"]


def bonus(slot: str, val: int) -> float:
    table = json.loads((ROOT / "data" / "stat-bonuses.json").read_text())[slot]
    return table[max(0, min(99, val))]


def fold(row: dict) -> dict:
    lvl = row["level"]
    lm = (lvl + 89) / 100.0
    conb = bonus("con", row["con"])
    menb = bonus("men", row["men"])
    strb = bonus("str", row["str"])
    intb = bonus("int", row["int"])
    dexb = bonus("dex", row["dex"])
    witb = bonus("wit", row["wit"])
    return {
        "maxHp": int(float(row["hp"]) * conb),
        "maxMp": int(float(row["mp"]) * menb),
        "pAtk": int(row["pAtk"]) * strb * lm,
        "pDef": max(1.0, int(row["pDef"]) * lm),
        "mAtk": int(row["mAtk"]) * intb * intb * lm * lm,
        "mDef": max(1.0, int(row["mDef"]) * menb * lm),
        "attackSpeed": max(1, round(int(row["attackSpeed"]) * dexb)),
        "castSpeed": int(333 * witb),
    }


def main() -> None:
    acis = sync_npc.load_acis_templates()
    cases = [
        ("gremlin-l1", 20001),
        ("velociraptor-l86", 22196),
        ("greyclaw-kutus-raid-l23", 25001),
        ("wolf-pet-template", 12077),
        ("doll-blader-summon-l58", 29023),
        ("behemoth-dragon-raid-l78", 29069),
        ("siege-golem-l1", 14737),
        ("men-default-acis-20", 20002),
    ]
    out = {"oracle": "MobiusFormulaDriver.measureNpc / aCis XML base stats", "cases": {}}
    for name, npc_id in cases:
        row = acis[npc_id]
        out["cases"][name] = {"npcId": npc_id, "base": row, "folded": fold(row)}
    path = ROOT / "data" / "acis-npc-import-goldens.json"
    path.write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {path}")


if __name__ == "__main__":
    main()
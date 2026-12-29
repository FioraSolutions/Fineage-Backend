#!/usr/bin/env python3
"""Import servitor beast-shot per-hit counts and pet per-level shot counts from Mobius CT 0 Interlude.

Servitors: <shots soul="N" spirit="M" /> on NPC templates -> data/npcs.json ssCount / spsCount.
Pets: <set name="soulshot_count" /> / spiritshot_count on each <stat level> -> data/pets.json level rows.

Usage:
  python3 tools/import_summon_beast_shots.py /path/to/L2J_Mobius/repo/root
"""
from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CHRONICLE = "L2J_Mobius_CT_0_Interlude"


def load_summon_npc_ids() -> set[int]:
    data = json.loads((ROOT / "data/summons.json").read_text(encoding="utf-8"))
    ids: set[int] = set()
    for skill in data.get("summons", data.get("skills", [])):
        for lv in skill.get("levels", []):
            nid = lv.get("npcId")
            if nid:
                ids.add(int(nid))
    return ids


def parse_npc_shots(mobius_root: Path) -> dict[int, tuple[int, int]]:
    npc_dir = mobius_root / CHRONICLE / "dist/game/data/stats/npcs"
    out: dict[int, tuple[int, int]] = {}
    for path in sorted(npc_dir.glob("*.xml")):
        text = path.read_text(encoding="utf-8")
        for m in re.finditer(r'<npc id="(\d+)"[^>]*>', text):
            nid = int(m.group(1))
            chunk = text[m.start() : m.start() + 8000]
            sm = re.search(r'<shots\s+soul="(\d+)"\s+spirit="(\d+)"\s*/>', chunk)
            if not sm:
                sm = re.search(r'<shots\s+spirit="(\d+)"\s+soul="(\d+)"\s*/>', chunk)
                if sm:
                    out[nid] = (int(sm.group(2)), int(sm.group(1)))
                continue
            out[nid] = (int(sm.group(1)), int(sm.group(2)))
    return out


def parse_pet_level_shots(mobius_root: Path) -> dict[int, dict[int, tuple[int, int]]]:
    """npcId -> level -> (ss, sps)."""
    pet_dir = mobius_root / CHRONICLE / "dist/game/data/stats/pets"
    out: dict[int, dict[int, tuple[int, int]]] = {}
    for path in sorted(pet_dir.glob("*.xml")):
        text = path.read_text(encoding="utf-8")
        m = re.search(r'<pet id="(\d+)"', text)
        if not m:
            continue
        npc_id = int(m.group(1))
        levels: dict[int, tuple[int, int]] = {}
        for lm in re.finditer(r'<stat level="(\d+)">(.*?)</stat>', text, re.S):
            level = int(lm.group(1))
            body = lm.group(2)
            ss_m = re.search(r'<set name="soulshot_count" val="(\d+)"', body)
            sps_m = re.search(r'<set name="spiritshot_count" val="(\d+)"', body)
            if ss_m and sps_m:
                levels[level] = (int(ss_m.group(1)), int(sps_m.group(1)))
        if levels:
            out[npc_id] = levels
    return out


def main() -> int:
    if len(sys.argv) != 2:
        print("usage: import_summon_beast_shots.py MOBIUS_REPO_ROOT", file=sys.stderr)
        return 2
    mobius_root = Path(sys.argv[1])
    summon_npc_ids = load_summon_npc_ids()
    npc_shots = parse_npc_shots(mobius_root)
    pet_shots = parse_pet_level_shots(mobius_root)

    npc_path = ROOT / "data/npcs.json"
    npc_doc = json.loads(npc_path.read_text(encoding="utf-8"))
    updated_npc = 0
    missing_servitor: list[int] = []
    for row in npc_doc["npcs"]:
        nid = row["npcId"]
        if nid not in summon_npc_ids:
            continue
        if nid in npc_shots:
            ss, sps = npc_shots[nid]
            if row.get("ssCount") != ss or row.get("spsCount") != sps:
                row["ssCount"] = ss
                row["spsCount"] = sps
                updated_npc += 1
        else:
            missing_servitor.append(nid)

    npc_doc["npcs"].sort(key=lambda r: r["npcId"])
    npc_path.write_text(json.dumps(npc_doc, indent=4, ensure_ascii=False) + "\n", encoding="utf-8")

    pets_path = ROOT / "data/pets.json"
    pets_doc = json.loads(pets_path.read_text(encoding="utf-8"))
    updated_pet_levels = 0
    missing_pet_level: list[str] = []
    for pet in pets_doc.get("pets", []):
        npc_id = pet["npcId"]
        level_map = pet_shots.get(npc_id)
        if not level_map:
            continue
        for lv_row in pet.get("levels", []):
            level = lv_row["level"]
            if level not in level_map:
                missing_pet_level.append(f"{npc_id}@{level}")
                continue
            ss, sps = level_map[level]
            if lv_row.get("ssCount") != ss or lv_row.get("spsCount") != sps:
                lv_row["ssCount"] = ss
                lv_row["spsCount"] = sps
                updated_pet_levels += 1

    pets_path.write_text(json.dumps(pets_doc, indent=1) + "\n", encoding="utf-8")

    print(f"servitor npc rows updated: {updated_npc}")
    print(f"pet level rows updated: {updated_pet_levels}")
    if missing_servitor:
        print("servitor npc ids missing <shots> in Mobius:", missing_servitor[:20], f"... total {len(missing_servitor)}")
    if missing_pet_level:
        print("pet levels missing shot counts:", missing_pet_level[:20], f"... total {len(missing_pet_level)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
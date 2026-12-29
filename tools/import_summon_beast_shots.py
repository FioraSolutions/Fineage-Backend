#!/usr/bin/env python3
"""Import pet per-level beast-shot counts from Mobius CT 0 Interlude.

Servitor ssCount/spsCount come from scripts/gen_npc_beast_shot_counts.py (regen_npcs pipeline).
Pets: <set name="soulshot_count" /> / spiritshot_count on each <stat level> -> data/pets.json.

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
    pet_shots = parse_pet_level_shots(mobius_root)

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

    print(f"pet level rows updated: {updated_pet_levels}")
    if missing_pet_level:
        print("pet levels missing shot counts:", missing_pet_level[:20], f"... total {len(missing_pet_level)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
#!/usr/bin/env python3
"""Import pet per-level beast-shot counts from Mobius CT 0 Interlude.

Servitor ssCount/spsCount come from scripts/gen_npc_beast_shot_counts.py (regen_npcs pipeline).
Pets: <set name="soulshot_count" /> / spiritshot_count on each <stat level> -> data/pets.json.

Usage:
  python3 tools/import_summon_beast_shots.py /path/to/L2J_Mobius/repo/root
  python3 tools/import_summon_beast_shots.py --self-test
"""
from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CHRONICLE = "L2J_Mobius_CT_0_Interlude"


def parse_pet_level_shots(pet_dir: Path) -> dict[int, dict[int, tuple[int, int]]]:
    """npcId -> level -> (ss, sps)."""
    out: dict[int, dict[int, tuple[int, int]]] = {}
    for path in sorted(pet_dir.glob("*.xml")):
        root = ET.parse(path).getroot()
        pet_el = root.find("pet")
        if pet_el is None:
            continue
        npc_id = int(pet_el.get("id", "0"))
        levels: dict[int, tuple[int, int]] = {}
        for stat in pet_el.iter("stat"):
            level_attr = stat.get("level")
            if not level_attr:
                continue
            level = int(level_attr)
            ss = sps = None
            for child in stat:
                if child.tag != "set":
                    continue
                name = child.get("name")
                val = child.get("val")
                if name == "soulshot_count" and val is not None:
                    ss = int(val)
                elif name == "spiritshot_count" and val is not None:
                    sps = int(val)
            if ss is not None and sps is not None:
                levels[level] = (ss, sps)
        if levels:
            out[npc_id] = levels
    return out


def self_test() -> None:
    import tempfile

    sample = """<?xml version="1.0" encoding="UTF-8"?>
<pets>
  <pet id="12077">
    <stat level="1">
      <set name="soulshot_count" val="1"/>
      <set name="spiritshot_count" val="1"/>
    </stat>
    <stat level="2">
      <set name="spiritshot_count" val="2"/>
      <set name="soulshot_count" val="2"/>
    </stat>
  </pet>
</pets>"""
    no_shots = """<?xml version="1.0" encoding="UTF-8"?>
<pets>
  <pet id="12078">
    <stat level="1">
      <set name="hp" val="100"/>
    </stat>
  </pet>
</pets>"""
    with tempfile.TemporaryDirectory() as tmp:
        d = Path(tmp)
        (d / "w.xml").write_text(sample, encoding="utf-8")
        (d / "noshot.xml").write_text(no_shots, encoding="utf-8")
        got = parse_pet_level_shots(d)
        assert got[12077][1] == (1, 1)
        assert got[12077][2] == (2, 2)
        assert 12078 not in got
    print("self-test ok: import_summon_beast_shots pet parse")


def main() -> int:
    if "--self-test" in sys.argv:
        self_test()
        return 0
    if len(sys.argv) != 2:
        print("usage: import_summon_beast_shots.py MOBIUS_REPO_ROOT", file=sys.stderr)
        return 2
    mobius_root = Path(sys.argv[1])
    pet_dir = mobius_root / CHRONICLE / "dist/game/data/stats/pets"
    pet_shots = parse_pet_level_shots(pet_dir)

    pets_path = ROOT / "data/pets.json"
    pets_doc = json.loads(pets_path.read_text(encoding="utf-8"))
    updated_pet_levels = 0
    missing_pet_level: list[str] = []
    pets_without_mobius_data: list[int] = []
    for pet in pets_doc.get("pets", []):
        npc_id = pet["npcId"]
        level_map = pet_shots.get(npc_id)
        if not level_map:
            pets_without_mobius_data.append(npc_id)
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
        print("ERROR: pet levels missing shot counts:", missing_pet_level[:20], f"... total {len(missing_pet_level)}", file=sys.stderr)
        return 1
    if pets_without_mobius_data:
        print(
            "ERROR: data/pets.json npcIds with no Mobius pet shot stats:",
            sorted(set(pets_without_mobius_data))[:20],
            f"... total {len(pets_without_mobius_data)}",
            file=sys.stderr,
        )
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
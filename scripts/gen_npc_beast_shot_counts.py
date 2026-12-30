#!/usr/bin/env python3
"""Patch servitor NPC rows in data/npcs.json with Mobius <shots soul="N" spirit="M"/> per-hit counts.

Only summon template npcIds from data/summons.json receive ssCount / spsCount; other rows are unchanged
and any stale ssCount/spsCount keys are stripped. Keeps one-NPC-per-line formatting.

Fails (exit 1) when a summon template lacks <shots> and is not in docs/beast-shot-servitor-gaps.md.

Usage:
  gen_npc_beast_shot_counts.py <mobius stats/npcs dir>
  gen_npc_beast_shot_counts.py --self-test
"""
from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
GAPS_DOC = REPO / "docs/beast-shot-servitor-gaps.md"


def load_summon_npc_ids() -> set[int]:
    data = json.loads((REPO / "data/summons.json").read_text(encoding="utf-8"))
    ids: set[int] = set()
    for skill in data.get("summons", data.get("skills", [])):
        for lv in skill.get("levels", []):
            nid = lv.get("npcId")
            if nid:
                ids.add(int(nid))
    return ids


def load_allowlist() -> set[int]:
    text = GAPS_DOC.read_text(encoding="utf-8")
    return {int(m.group(1)) for m in re.finditer(r"^\|\s*(\d+)\s*\|", text, re.M)}


def parse_shots(npc_dir: Path) -> dict[int, tuple[int, int]]:
    out: dict[int, tuple[int, int]] = {}
    for path in sorted(npc_dir.glob("*.xml")):
        root = ET.parse(path).getroot()
        for npc in root.iter("npc"):
            nid_attr = npc.get("id")
            if not nid_attr:
                continue
            nid = int(nid_attr)
            shots = npc.find("shots")
            if shots is None:
                continue
            soul = shots.get("soul")
            spirit = shots.get("spirit")
            if soul is None or spirit is None:
                continue
            out[nid] = (int(soul), int(spirit))
    return out


def write_npcs(data: dict) -> None:
    path = REPO / "data" / "npcs.json"
    lines = ["{", f'  "source": {json.dumps(data.get("source", ""))},', '  "npcs": [']
    for i, npc in enumerate(data["npcs"]):
        comma = "," if i + 1 < len(data["npcs"]) else ""
        lines.append("    " + json.dumps(npc, ensure_ascii=False, separators=(", ", ": ")) + comma)
    lines.append("  ]")
    lines.append("}")
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def apply_patches(npc_dir: Path) -> tuple[int, list[int]]:
    summon_ids = load_summon_npc_ids()
    allowlist = load_allowlist()
    shots_by_id = parse_shots(npc_dir)

    missing = sorted(nid for nid in summon_ids if nid not in shots_by_id and nid not in allowlist)
    if missing:
        print("ERROR: summon npc templates missing <shots> and not allowlisted:", missing, file=sys.stderr)
        raise SystemExit(1)

    path = REPO / "data" / "npcs.json"
    data = json.loads(path.read_text(encoding="utf-8"))
    patched = 0
    for npc in data["npcs"]:
        npc.pop("ssCount", None)
        npc.pop("spsCount", None)
        nid = npc["npcId"]
        if nid not in summon_ids:
            continue
        if nid in shots_by_id:
            ss, sps = shots_by_id[nid]
            npc["ssCount"] = ss
            npc["spsCount"] = sps
            patched += 1

    write_npcs(data)
    allow_missing = sorted(nid for nid in summon_ids if nid not in shots_by_id and nid in allowlist)
    print(
        f"beast shot ssCount/spsCount on {patched}/{len(summon_ids)} summon npc templates "
        f"({len(shots_by_id)} <shots> in Mobius XML; allowlisted without shots: {len(allow_missing)})"
    )
    return patched, allow_missing


def self_test() -> None:
    import tempfile

    xml_neighbor = """<?xml version="1.0" encoding="UTF-8"?>
<list>
  <npc id="14001" name="A">
    <shots soul="3" spirit="1"/>
  </npc>
  <npc id="14002" name="B">
    <shots soul="9" spirit="9"/>
  </npc>
</list>"""
    xml_reorder = """<?xml version="1.0" encoding="UTF-8"?>
<list>
  <npc id="14003" name="C">
    <shots spirit="5" soul="4" blessed="no"/>
  </npc>
  <npc id="14004" name="NoShots"/>
</list>"""
    with tempfile.TemporaryDirectory() as tmp:
        d = Path(tmp)
        (d / "a.xml").write_text(xml_neighbor, encoding="utf-8")
        (d / "b.xml").write_text(xml_reorder, encoding="utf-8")
        shots = parse_shots(d)
        assert shots[14001] == (3, 1), shots.get(14001)
        assert shots[14002] == (9, 9)
        assert shots[14003] == (4, 5), shots.get(14003)
        assert 14004 not in shots
    print("self-test ok: gen_npc_beast_shot_counts parse_shots")


def main() -> None:
    if "--self-test" in sys.argv:
        self_test()
        return
    if len(sys.argv) != 2:
        raise SystemExit("usage: gen_npc_beast_shot_counts.py <mobius stats/npcs dir>")
    apply_patches(Path(sys.argv[1]))


if __name__ == "__main__":
    main()
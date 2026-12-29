#!/usr/bin/env python3
"""Patch servitor NPC rows in data/npcs.json with Mobius <shots soul="N" spirit="M"/> per-hit counts.

Only summon template npcIds from data/summons.json receive ssCount / spsCount; other rows are unchanged
and any stale ssCount/spsCount keys are stripped. Keeps one-NPC-per-line formatting.

Usage: gen_npc_beast_shot_counts.py <mobius stats/npcs dir>
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent


def load_summon_npc_ids() -> set[int]:
    data = json.loads((REPO / "data/summons.json").read_text(encoding="utf-8"))
    ids: set[int] = set()
    for skill in data.get("summons", data.get("skills", [])):
        for lv in skill.get("levels", []):
            nid = lv.get("npcId")
            if nid:
                ids.add(int(nid))
    return ids


def parse_shots(npc_dir: Path) -> dict[int, tuple[int, int]]:
    out: dict[int, tuple[int, int]] = {}
    for path in sorted(npc_dir.glob("*.xml")):
        text = re.sub(r"<!--.*?-->", "", path.read_text(encoding="utf-8"), flags=re.S)
        for m in re.finditer(r'<npc id="(\d+)"[^>]*>', text):
            nid = int(m.group(1))
            chunk = text[m.start() : m.start() + 8000]
            sm = re.search(r'<shots\s+soul="(\d+)"\s+spirit="(\d+)"\s*/>', chunk)
            if sm:
                out[nid] = (int(sm.group(1)), int(sm.group(2)))
                continue
            sm = re.search(r'<shots\s+spirit="(\d+)"\s+soul="(\d+)"\s*/>', chunk)
            if sm:
                out[nid] = (int(sm.group(2)), int(sm.group(1)))
    return out


def main() -> None:
    npc_dir = Path(sys.argv[1])
    summon_ids = load_summon_npc_ids()
    shots_by_id = parse_shots(npc_dir)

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

    lines = ["{", f'  "source": {json.dumps(data.get("source", ""))},', '  "npcs": [']
    for i, npc in enumerate(data["npcs"]):
        comma = "," if i + 1 < len(data["npcs"]) else ""
        lines.append("    " + json.dumps(npc, ensure_ascii=False, separators=(", ", ": ")) + comma)
    lines.append("  ]")
    lines.append("}")
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(
        f"beast shot ssCount/spsCount on {patched}/{len(summon_ids)} summon npc templates "
        f"({len(shots_by_id)} <shots> in Mobius XML)"
    )


if __name__ == "__main__":
    main()
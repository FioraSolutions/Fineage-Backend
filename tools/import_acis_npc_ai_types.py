#!/usr/bin/env python3
"""Extract aCis 382 <ai type="..."> into data/npc-ai-types.json (NpcAiTypeCatalog)."""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ACIS_NPCS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "npcs"
OUT = ROOT / "data" / "npc-ai-types.json"

VALID = frozenset({"DEFAULT", "ARCHER", "MAGE", "HEALER", "CORPSE"})


def local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def main() -> int:
    if not ACIS_NPCS.is_dir():
        print(f"missing aCis npc xml dir: {ACIS_NPCS}", file=sys.stderr)
        return 1

    rows: list[dict[str, object]] = []
    for path in sorted(ACIS_NPCS.glob("*.xml")):
        if path.name == "SHA256SUMS.txt":
            continue
        root = ET.parse(path).getroot()
        for node in root:
            if local(node.tag) != "npc":
                continue
            npc_id = int(node.attrib["id"])
            ai_el = next((c for c in node if local(c.tag) == "ai"), None)
            raw = (ai_el.attrib.get("type") if ai_el is not None else None) or "DEFAULT"
            ai_type = raw.strip().upper()
            if ai_type not in VALID:
                print(f"unknown ai type {ai_type!r} on npc {npc_id} in {path.name}", file=sys.stderr)
                return 1
            rows.append({"npcId": npc_id, "aiType": ai_type})

    rows.sort(key=lambda r: r["npcId"])
    OUT.write_text(json.dumps({"npcs": rows}, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {len(rows)} rows to {OUT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
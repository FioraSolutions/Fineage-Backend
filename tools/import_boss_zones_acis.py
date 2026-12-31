#!/usr/bin/env python3
"""Merge pinned aCis Interlude C6 BossZone.xml rows into data/zone-types.json.

BossZone polygons and stats come only from ref/acis-382-stable — not Mobius import_zone_types.py.

Usage:
  python3 tools/import_boss_zones_acis.py
  python3 tools/import_boss_zones_acis.py --check   # exit 1 if zone-types.json drifts from pin
"""

from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
ACIS_XML = REPO / "ref" / "acis-382-stable" / "data" / "xml" / "zones" / "BossZone.xml"
ZONE_TYPES = REPO / "data" / "zone-types.json"

# PR B (#1607): enable zones that have Fineage entrances or are open (no InvadeTime). Others stay disabled.
ENABLED_IDS = {
    110002,  # Baium Boss
    # 110004 Fire 1, 110005 Fire 2: pinned InvadeTime=1800000, zero allowPlayerEntry in pin — disabled until route parity
    110006,  # Royal Rush 1
    110007,  # Royal Rush 2
    110008,  # Royal Rush 3
    110009,  # Royal Rush 4
    110010,  # Valakas Boss
    110012,  # Frintezza
    110017,  # Queen Ant Boss (no InvadeTime — open)
}
# Kept disabled until entrances exist: 110000 Zaken, 110001 Antharas, 110003 Anakim/Lilith,
# 110011 Sailren, 110013–110015 Ice Fairy 1–3, 110016 Altar of Sacrifice


def zone_name(raw: str, zone_id: int) -> str:
    m = re.search(rf'<zone id="{zone_id}"[^>]*>\s*<!--\s*(.*?)\s*-->', raw)
    if not m:
        raise SystemExit(f"missing <!-- name --> for aCis BossZone id={zone_id}")
    return m.group(1).strip()


def parse_acis_boss_zones() -> list[dict]:
    raw = ACIS_XML.read_text(encoding="utf-8")
    rows: list[dict] = []
    for z in ET.parse(ACIS_XML).getroot().findall("zone"):
        zone_id = int(z.attrib["id"])
        shape = z.attrib["shape"]
        min_z = int(z.attrib["minZ"])
        max_z = int(z.attrib["maxZ"])
        stats = {s.attrib["name"]: s.attrib["val"] for s in z.findall("stat")}
        nodes = [[int(n.attrib["x"]), int(n.attrib["y"])] for n in z.findall("node")]
        if shape != "NPoly" or len(nodes) < 3:
            raise SystemExit(f"unsupported boss zone id={zone_id} shape={shape!r} nodes={len(nodes)}")
        row_stats = dict(stats)
        if zone_id not in ENABLED_IDS:
            row_stats = {"default_enabled": "false", **row_stats}
        rows.append(
            {
                "type": "BossZone",
                "name": zone_name(raw, zone_id),
                "shape": shape,
                "minZ": min_z,
                "maxZ": max_z,
                "nodes": nodes,
                "stats": row_stats,
                "id": zone_id,
            }
        )
    rows.sort(key=lambda r: r["id"])
    if len(rows) != 18 or rows[0]["id"] != 110000 or rows[-1]["id"] != 110017:
        raise SystemExit(f"expected 18 boss zones 110000–110017, got {len(rows)}")
    return rows


def merge_into_zone_types(boss_rows: list[dict]) -> dict:
    payload = json.loads(ZONE_TYPES.read_text(encoding="utf-8"))
    kept = [z for z in payload["zones"] if z.get("type") != "BossZone"]
    payload["zones"] = kept + boss_rows
    return payload


def main() -> None:
    check_only = "--check" in sys.argv
    boss_rows = parse_acis_boss_zones()
    merged = merge_into_zone_types(boss_rows)
    expected_text = json.dumps(merged, separators=(",", ":"), ensure_ascii=False) + "\n"
    if check_only:
        actual = ZONE_TYPES.read_text(encoding="utf-8")
        if actual != expected_text:
            print("data/zone-types.json BossZone section drifts from pinned aCis BossZone.xml", file=sys.stderr)
            print("run: python3 tools/import_boss_zones_acis.py", file=sys.stderr)
            raise SystemExit(1)
        print("BossZone data matches pin")
        return
    ZONE_TYPES.write_text(expected_text, encoding="utf-8")
    print(f"wrote {len(boss_rows)} BossZone rows from {ACIS_XML} into {ZONE_TYPES}")


if __name__ == "__main__":
    main()
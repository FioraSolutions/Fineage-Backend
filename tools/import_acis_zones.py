#!/usr/bin/env python3
"""Merge pinned aCis Interlude C6 zone rows into data/zone-types.json.

Sources (not Mobius import_zone_types.py):
  - BossZone.xml — all boss polygons + stats
  - EffectZone.xml — godad_swamp_pc1…26 (Goddard swamp player poison)
  - TownZone.xml — Primeval Isle (Town Zone) NPoly (townId 19)

Usage:
  python3 tools/import_acis_zones.py
  python3 tools/import_acis_zones.py --check   # exit 1 if zone-types.json drifts from pin
"""

from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
BOSS_XML = REPO / "ref" / "acis-382-stable" / "data" / "xml" / "zones" / "BossZone.xml"
EFFECT_XML = REPO / "ref" / "acis-382-stable" / "data" / "xml" / "zones" / "EffectZone.xml"
TOWN_XML = REPO / "ref" / "acis-382-stable" / "data" / "xml" / "zones" / "TownZone.xml"
ZONE_TYPES = REPO / "data" / "zone-types.json"

PRIMEVAL_TOWN_NAME = "Primeval Isle (Town Zone)"

GODAD_SWAMP_PC_PREFIX = "godad_swamp_pc"

# PR B (#1607): enable zones with Fineage entrances or open lairs (no InvadeTime). Fire 1/2 off until route parity.
ENABLED_BOSS_IDS = {
    110002,  # Baium Boss
    # 110004 Fire 1, 110005 Fire 2: pinned InvadeTime=1800000, no allowPlayerEntry in pin
    110006,  # Royal Rush 1
    110007,  # Royal Rush 2
    110008,  # Royal Rush 3
    110009,  # Royal Rush 4
    110010,  # Valakas Boss
    110012,  # Frintezza
    110017,  # Queen Ant Boss (no InvadeTime — open)
}


def boss_zone_name(raw: str, zone_id: int) -> str:
    m = re.search(rf'<zone id="{zone_id}"[^>]*>\s*<!--\s*(.*?)\s*-->', raw)
    if not m:
        raise SystemExit(f"missing <!-- name --> for aCis BossZone id={zone_id}")
    return m.group(1).strip()


def parse_acis_boss_zones() -> list[dict]:
    raw = BOSS_XML.read_text(encoding="utf-8")
    rows: list[dict] = []
    for z in ET.parse(BOSS_XML).getroot().findall("zone"):
        zone_id = int(z.attrib["id"])
        shape = z.attrib["shape"]
        min_z = int(z.attrib["minZ"])
        max_z = int(z.attrib["maxZ"])
        stats = {s.attrib["name"]: s.attrib["val"] for s in z.findall("stat")}
        nodes = [[int(n.attrib["x"]), int(n.attrib["y"])] for n in z.findall("node")]
        if shape != "NPoly" or len(nodes) < 3:
            raise SystemExit(f"unsupported boss zone id={zone_id} shape={shape!r} nodes={len(nodes)}")
        row_stats = dict(stats)
        if zone_id not in ENABLED_BOSS_IDS:
            row_stats = {"default_enabled": "false", **row_stats}
        rows.append(
            {
                "type": "BossZone",
                "name": boss_zone_name(raw, zone_id),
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


def canonical_godad_swamp_pc_name(comment: str) -> str:
    """aCis comment typo godad_swamp_pcr21 → godad_swamp_pc21."""
    raw = comment.strip()
    if raw == "godad_swamp_pcr21":
        return "godad_swamp_pc21"
    if re.fullmatch(r"godad_swamp_pc\d+", raw):
        return raw
    raise SystemExit(f"unexpected godad swamp PC comment {raw!r}")


def translate_effect_stats(xml_stats: dict[str, str]) -> dict[str, str]:
    out: dict[str, str] = {}
    for name, val in xml_stats.items():
        if name == "skill":
            token = val if val.endswith(";") else f"{val};"
            out["skillIdLvl"] = token
        elif name == "reuseDelay":
            out["reuse"] = val
        elif name in ("initialDelay", "chance"):
            out[name] = val
        else:
            raise SystemExit(f"unsupported aCis EffectZone stat {name!r} for {GODAD_SWAMP_PC_PREFIX}")
    return out


def parse_acis_godad_swamp_pc_zones() -> list[dict]:
    raw = EFFECT_XML.read_text(encoding="utf-8")
    pattern = re.compile(
        r'<zone shape="(NPoly)" minZ="(-?\d+)" maxZ="(-?\d+)">\s*<!--\s*(godad_swamp_pc\w+)\s*-->'
        r"\s*(.*?)</zone>",
        re.DOTALL,
    )
    rows: list[dict] = []
    for m in pattern.finditer(raw):
        comment = m.group(4)
        if not comment.startswith(GODAD_SWAMP_PC_PREFIX):
            continue
        name = canonical_godad_swamp_pc_name(comment)
        inner = f'<zone shape="{m.group(1)}" minZ="{m.group(2)}" maxZ="{m.group(3)}">{m.group(5)}</zone>'
        z = ET.fromstring(inner)
        stats = {s.attrib["name"]: s.attrib["val"] for s in z.findall("stat")}
        nodes = [[int(n.attrib["x"]), int(n.attrib["y"])] for n in z.findall("node")]
        if len(nodes) < 3:
            raise SystemExit(f"{name}: NPoly needs >= 3 nodes, got {len(nodes)}")
        rows.append(
            {
                "type": "EffectZone",
                "name": name,
                "shape": "NPoly",
                "minZ": int(m.group(2)),
                "maxZ": int(m.group(3)),
                "nodes": nodes,
                "stats": translate_effect_stats(stats),
            }
        )

    by_name = {r["name"]: r for r in rows}
    expected = {f"{GODAD_SWAMP_PC_PREFIX}{i}" for i in range(1, 27)}
    if set(by_name) != expected:
        missing = sorted(expected - set(by_name))
        extra = sorted(set(by_name) - expected)
        raise SystemExit(
            f"expected 26 distinct {GODAD_SWAMP_PC_PREFIX}1…26 zones, "
            f"got {len(by_name)} missing={missing!r} extra={extra!r}"
        )
    return [by_name[f"{GODAD_SWAMP_PC_PREFIX}{i}"] for i in range(1, 27)]


def parse_acis_primeval_town_zone() -> dict:
    if not TOWN_XML.is_file():
        raise SystemExit(f"missing aCis TownZone.xml: {TOWN_XML}")
    raw = TOWN_XML.read_text(encoding="utf-8")
    marker = f"<!-- {PRIMEVAL_TOWN_NAME} -->"
    if marker not in raw:
        raise SystemExit(f"missing {marker!r} in {TOWN_XML}")
    start = raw.rfind("<zone", 0, raw.index(marker))
    end = raw.index("</zone>", raw.index(marker)) + len("</zone>")
    zone = ET.fromstring(raw[start:end])
    shape = zone.attrib["shape"]
    if shape != "NPoly":
        raise SystemExit(f"Primeval town zone expected NPoly, got {shape!r}")
    stats = {s.attrib["name"]: s.attrib["val"] for s in zone.findall("stat")}
    if stats.get("townId") != "19":
        raise SystemExit(f"Primeval town zone townId must be 19, got {stats!r}")
    nodes = [[int(n.attrib["x"]), int(n.attrib["y"])] for n in zone.findall("node")]
    if len(nodes) < 3:
        raise SystemExit(f"Primeval NPoly needs >= 3 nodes, got {len(nodes)}")
    spawns = [
        {"x": int(s.attrib["x"]), "y": int(s.attrib["y"]), "z": int(s.attrib["z"])}
        for s in zone.findall("spawn")
    ]
    return {
        "type": "TownZone",
        "name": PRIMEVAL_TOWN_NAME,
        "shape": shape,
        "minZ": int(zone.attrib["minZ"]),
        "maxZ": int(zone.attrib["maxZ"]),
        "nodes": nodes,
        "stats": stats,
        "spawns": spawns,
    }


def merge_into_zone_types(boss_rows: list[dict], godad_rows: list[dict], primeval: dict) -> dict:
    payload = json.loads(ZONE_TYPES.read_text(encoding="utf-8"))
    primeval_id = next(
        (z.get("id") for z in payload["zones"] if z.get("name") == PRIMEVAL_TOWN_NAME),
        None,
    )
    if primeval_id is not None:
        primeval = {**primeval, "id": primeval_id}

    def keep(z: dict) -> bool:
        if z.get("type") == "BossZone":
            return False
        if z.get("type") == "EffectZone" and str(z.get("name", "")).startswith(GODAD_SWAMP_PC_PREFIX):
            return False
        if z.get("name") == PRIMEVAL_TOWN_NAME:
            return False
        return True

    payload["zones"] = [z for z in payload["zones"] if keep(z)] + godad_rows + boss_rows
    # Keep Primeval near other town zones (insert before first TownZone after merge if missing).
    insert_at = next(
        (i for i, z in enumerate(payload["zones"]) if z.get("type") == "TownZone"),
        len(payload["zones"]),
    )
    payload["zones"].insert(insert_at, primeval)
    return payload


def main() -> None:
    check_only = "--check" in sys.argv
    boss_rows = parse_acis_boss_zones()
    godad_rows = parse_acis_godad_swamp_pc_zones()
    primeval = parse_acis_primeval_town_zone()
    merged = merge_into_zone_types(boss_rows, godad_rows, primeval)
    expected_text = json.dumps(merged, separators=(",", ":"), ensure_ascii=False) + "\n"
    if check_only:
        actual = ZONE_TYPES.read_text(encoding="utf-8")
        if actual != expected_text:
            print("data/zone-types.json drifts from pinned aCis zone XML", file=sys.stderr)
            print("run: python3 tools/import_acis_zones.py", file=sys.stderr)
            raise SystemExit(1)
        print("aCis BossZone + godad_swamp_pc EffectZone + Primeval TownZone match pin")
        return
    ZONE_TYPES.write_text(expected_text, encoding="utf-8")
    print(
        f"wrote {len(boss_rows)} BossZone + {len(godad_rows)} godad_swamp_pc EffectZone + "
        f"Primeval TownZone into {ZONE_TYPES}"
    )


if __name__ == "__main__":
    main()
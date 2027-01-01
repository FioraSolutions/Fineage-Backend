#!/usr/bin/env python3
"""Overlay pinned aCis Interlude C6 gatekeeper coords/fees onto data/teleports.json.

Gatekeeper list structure (npc ids, list names, destination names, indices, castle
siege ids, token fees) is preserved from the committed catalog. Each NORMAL adena
destination carries a stable ``acisTeleportId`` that selects a row from
ref/acis-382-stable/data/xml/teleportLocations.xml; coordinates and ``feeCount`` are
always taken from that row on regenerate.

Sources:
  - teleportLocations.xml (aCis 382 datapack pin)
  - data/html/teleporter/*.htm legacy ``_goto <id>`` links (when present)
  - existing data/teleports.json (catalog shape + castleIds / feeItemId rows)

Usage:
  python3 tools/import_acis_teleports.py
  python3 tools/import_acis_teleports.py --check
"""

from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
ACIS_XML = REPO / "ref" / "acis-382-stable" / "data" / "xml" / "teleportLocations.xml"
TELEPORTS = REPO / "data" / "teleports.json"
HTML_DIR = REPO / "data" / "html" / "teleporter"

COORD_TOLERANCE = 8
NORMAL_TYPE = "NORMAL"
ADENA = 57

GOTO_MSG = re.compile(
    r'npc_%objectId%_goto\s+(\d+)"(?:\s+msg="811;([^"]+)")?',
    re.IGNORECASE,
)
def norm_name(text: str) -> str:
    return re.sub(r"[^0-9a-z]", "", (text or "").lower())


def load_acis_rows() -> dict[int, dict]:
    if not ACIS_XML.is_file():
        raise SystemExit(f"missing pinned aCis teleport XML: {ACIS_XML}")
    rows: dict[int, dict] = {}
    for node in ET.parse(ACIS_XML).getroot().findall("teleport"):
        tid = int(node.attrib["id"])
        rows[tid] = {
            "id": tid,
            "x": int(node.attrib["x"]),
            "y": int(node.attrib["y"]),
            "z": int(node.attrib["z"]),
            "price": int(node.attrib["price"]),
        }
    if len(rows) < 600:
        raise SystemExit(f"expected hundreds of aCis teleport rows, got {len(rows)}")
    return rows


def parse_html_goto_hints() -> dict[tuple[int, str, str], int]:
    """(npcId, listName, normalizedDestinationName) -> aCis teleport id from HTML."""
    hints: dict[tuple[int, str, str], int] = {}
    if not HTML_DIR.is_dir():
        return hints
    page_npc = re.compile(r"^(\d+)(?:-\d+)?\.htm$", re.IGNORECASE)
    for path in sorted(HTML_DIR.glob("*.htm")):
        m = page_npc.match(path.name)
        if not m:
            continue
        npc_id = int(m.group(1))
        text = path.read_text(encoding="utf-8", errors="replace")
        for gm in GOTO_MSG.finditer(text):
            acis_id = int(gm.group(1))
            if gm.group(2):
                key = (npc_id, NORMAL_TYPE, norm_name(gm.group(2)))
                hints.setdefault(key, acis_id)
    return hints


def dist2(a: tuple[int, int, int], b: tuple[int, int, int]) -> int:
    return (a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2 + (a[2] - b[2]) ** 2


def resolve_acis_id(
    npc_id: int,
    list_name: str,
    loc: dict,
    used_in_list: set[int],
    acis: dict[int, dict],
    goto_hints: dict[tuple[int, str, str], int],
) -> int:
    existing = loc.get("acisTeleportId")
    if existing is not None:
        tid = int(existing)
        if tid not in acis:
            raise SystemExit(
                f"teleports.json npc {npc_id} list {list_name} location {loc.get('id')}: "
                f"unknown acisTeleportId={tid}"
            )
        return tid

    hint_key = (npc_id, list_name.upper(), norm_name(loc.get("name", "")))
    if hint_key in goto_hints and goto_hints[hint_key] > 0:
        tid = goto_hints[hint_key]
        if tid in used_in_list:
            raise SystemExit(
                f"duplicate acis id {tid} from HTML for npc {npc_id} list {list_name} "
                f"location {loc.get('id')} {loc.get('name')!r}"
            )
        return tid

    x, y, z, fee = loc["x"], loc["y"], loc["z"], loc["feeCount"]
    exact = [
        r
        for r in acis.values()
        if r["id"] not in used_in_list
        and abs(r["x"] - x) <= COORD_TOLERANCE
        and abs(r["y"] - y) <= COORD_TOLERANCE
        and abs(r["z"] - z) <= COORD_TOLERANCE
        and r["price"] == fee
    ]
    if len(exact) == 1:
        return exact[0]["id"]
    if len(exact) > 1:
        return min(r["id"] for r in exact)

    by_fee = [r for r in acis.values() if r["id"] not in used_in_list and r["price"] == fee]
    candidates = by_fee
    if not candidates:
        candidates = [
            r
            for r in acis.values()
            if r["id"] not in used_in_list
            and abs(r["x"] - x) <= COORD_TOLERANCE
            and abs(r["y"] - y) <= COORD_TOLERANCE
            and abs(r["z"] - z) <= COORD_TOLERANCE
        ]
    if not candidates:
        raise SystemExit(
            f"no aCis teleport row for npc {npc_id} list {list_name} location {loc.get('id')} "
            f"{loc.get('name')!r} mobius=({x},{y},{z}) fee={fee}"
        )
    mobius_xyz = (x, y, z)
    best_dist = None
    best_ids: list[int] = []
    for row in candidates:
        d = dist2((row["x"], row["y"], row["z"]), mobius_xyz)
        if best_dist is None or d < best_dist:
            best_dist = d
            best_ids = [row["id"]]
        elif d == best_dist:
            best_ids.append(row["id"])
    return min(best_ids)


def overlay_acis(doc: dict, acis: dict[int, dict]) -> dict:
    goto_hints = parse_html_goto_hints()
    out = json.loads(json.dumps(doc))
    for gatekeeper in out.get("gatekeepers") or []:
        npc_id = int(gatekeeper["npcId"])
        for lst in gatekeeper.get("lists") or []:
            list_type = (lst.get("type") or "").upper()
            list_name = (lst.get("name") or list_type).strip()
            if list_type != NORMAL_TYPE:
                continue
            used: set[int] = set()
            for loc in lst.get("locations") or []:
                if loc.get("feeItemId") and int(loc["feeItemId"]) != ADENA:
                    continue
                tid = resolve_acis_id(npc_id, list_name, loc, used, acis, goto_hints)
                if tid in used:
                    raise SystemExit(
                        f"npc {npc_id} list {list_name}: reuses aCis teleport id {tid} at "
                        f"location {loc.get('id')} {loc.get('name')!r}"
                    )
                used.add(tid)
                row = acis[tid]
                loc["acisTeleportId"] = tid
                loc["x"] = row["x"]
                loc["y"] = row["y"]
                loc["z"] = row["z"]
                loc["feeCount"] = row["price"]
                if "feeItemId" in loc and int(loc.get("feeItemId", ADENA)) == ADENA:
                    loc.pop("feeItemId", None)
    return out


def build_reference() -> str:
    return (
        "Gatekeeper list structure from L2J Mobius CT 0 Interlude teleporters (names, indices, "
        "siege castleIds, token lists). NORMAL adena destination coordinates and fees come from "
        "pinned aCis ref/acis-382-stable/data/xml/teleportLocations.xml via acisTeleportId. "
        "Import: tools/import_acis_teleports.py."
    )


def generate() -> dict:
    if not TELEPORTS.is_file():
        raise SystemExit(f"missing {TELEPORTS}")
    doc = json.loads(TELEPORTS.read_text(encoding="utf-8"))
    acis = load_acis_rows()
    merged = overlay_acis(doc, acis)
    merged["reference"] = build_reference()
    return merged


def canonical_text(doc: dict) -> str:
    return json.dumps(doc, indent=2, ensure_ascii=False) + "\n"


def main() -> None:
    check_only = "--check" in sys.argv
    doc = generate()
    text = canonical_text(doc)
    if check_only:
        actual = TELEPORTS.read_text(encoding="utf-8")
        if actual != text:
            print("data/teleports.json drifts from pinned aCis teleportLocations.xml", file=sys.stderr)
            print("run: python3 tools/import_acis_teleports.py", file=sys.stderr)
            raise SystemExit(1)
        print("aCis gatekeeper NORMAL adena teleports match pin")
        return
    TELEPORTS.write_text(text, encoding="utf-8")
    normal = sum(
        1
        for g in doc["gatekeepers"]
        for lst in g["lists"]
        if lst.get("type") == NORMAL_TYPE
        for loc in lst["locations"]
        if not loc.get("feeItemId")
    )
    print(f"wrote {TELEPORTS} ({normal} NORMAL adena destinations from aCis pin)")


if __name__ == "__main__":
    main()
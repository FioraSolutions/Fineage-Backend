#!/usr/bin/env python3
"""Compare Fineage data/npcs.json move stats with aCis Interlude NPC XML.

aCis source (not vendored in this repo): ``aCis_datapack/data/xml/npcs/*.xml``
with per-npc ``<set name="dex" val="…"/>``, ``runSpd``, ``walkSpd`` (same retail
Interlude fields as L2J Mobius CT 0 ``stats/npcs``). Fineage ``data/npcs.json`` is
transcribed from Mobius CT 0 Interlude; this script is the aCis-named parity gate
when an aCis datapack tree is available locally or in CI.

Usage:
  python3 scripts/compare_npcs_acis_move_speed.py --acis-dir /path/to/data/xml/npcs
  python3 scripts/compare_npcs_acis_move_speed.py --acis-dir <dir> --check
  python3 scripts/compare_npcs_acis_move_speed.py --audit-fineage-only
"""

from __future__ import annotations

import argparse
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NPCS_JSON = ROOT / "data" / "npcs.json"
FIXTURE_ACIS = ROOT / "tests" / "Fineage.Game.Tests" / "Fixtures" / "acis-npc-xml"
BASELINE = ROOT / "tests" / "Fineage.Game.Tests" / "Fixtures" / "acis-npc-move-speed-diff-count.json"


def parse_acis_npc_dir(acis_dir: Path) -> dict[int, dict[str, float | int]]:
    by_id: dict[int, dict[str, float | int]] = {}
    for path in sorted(acis_dir.glob("*.xml")):
        root = ET.parse(path).getroot()
        for node in root.findall(".//npc"):
            npc_id = int(node.attrib["id"])
            sets = {s.attrib["name"]: s.attrib["val"] for s in node.findall("set")}
            row: dict[str, float | int] = {"npcId": npc_id}
            if "dex" in sets:
                row["dex"] = int(float(sets["dex"]))
            if "runSpd" in sets:
                row["runSpeed"] = float(sets["runSpd"])
            if "walkSpd" in sets:
                row["walkSpeed"] = float(sets["walkSpd"])
            by_id[npc_id] = row
    return by_id


def load_fineage() -> dict[int, dict]:
    data = json.loads(NPCS_JSON.read_text(encoding="utf-8"))
    return {int(n["npcId"]): n for n in data["npcs"]}


def compare(fineage: dict[int, dict], acis: dict[int, dict]) -> list[str]:
    diffs: list[str] = []
    for npc_id in sorted(set(fineage) & set(acis)):
        f = fineage[npc_id]
        a = acis[npc_id]
        for key, acis_key in (("dex", "dex"), ("runSpeed", "runSpeed"), ("walkSpeed", "walkSpeed")):
            if acis_key not in a and key not in f:
                continue
            fv = f.get(key)
            av = a.get(acis_key)
            if av is None:
                diffs.append(f"{npc_id}: missing aCis {acis_key}")
                continue
            if fv is None:
                diffs.append(f"{npc_id}: missing Fineage {key}")
                continue
            if key == "dex":
                if int(fv) != int(av):
                    diffs.append(f"{npc_id}: dex fineage={fv} acis={av}")
            else:
                if abs(float(fv) - float(av)) > 0.01:
                    diffs.append(f"{npc_id}: {key} fineage={fv} acis={av}")
    return diffs


def audit_fineage_dex(fineage: dict[int, dict]) -> list[int]:
    bad: list[int] = []
    for npc_id, row in fineage.items():
        if int(row.get("dex", 0)) <= 0:
            bad.append(npc_id)
    return bad


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--acis-dir", type=Path, help="aCis data/xml/npcs directory")
    parser.add_argument("--check", action="store_true", help="Exit 1 when diff count != baseline")
    parser.add_argument("--audit-fineage-only", action="store_true", help="Only audit dex>0 in npcs.json")
    args = parser.parse_args()

    fineage = load_fineage()
    invalid_dex = audit_fineage_dex(fineage)

    report = {
        "source": "aCis_datapack/data/xml/npcs (Interlude C6); Fineage data/npcs.json from Mobius CT0 Interlude",
        "fineage_template_count": len(fineage),
        "fineage_dex_invalid_count": len(invalid_dex),
        "acis_templates_compared": 0,
        "diff_count": 0,
    }

    if invalid_dex:
        print(f"WARN: {len(invalid_dex)} Fineage templates have dex<=0", file=sys.stderr)

    if args.audit_fineage_only:
        print(json.dumps(report, indent=2))
        return 1 if invalid_dex else 0

    acis_dir = args.acis_dir
    if acis_dir is None:
        acis_dir = FIXTURE_ACIS if FIXTURE_ACIS.is_dir() else None

    if acis_dir is None:
        print("SKIP: no --acis-dir and fixture missing; audit only.", file=sys.stderr)
        print(json.dumps(report, indent=2))
        return 1 if invalid_dex else 0

    acis = parse_acis_npc_dir(acis_dir)
    report["acis_templates_compared"] = len(set(fineage) & set(acis))
    diffs = compare(fineage, acis)
    report["diff_count"] = len(diffs)
    if diffs:
        print("\n".join(diffs[:50]), file=sys.stderr)
        if len(diffs) > 50:
            print(f"... and {len(diffs) - 50} more", file=sys.stderr)

    print(json.dumps(report, indent=2))

    if args.check and BASELINE.exists():
        expected = json.loads(BASELINE.read_text(encoding="utf-8"))
        if report["diff_count"] != expected.get("diff_count", 0):
            print(
                f"FAIL: diff_count {report['diff_count']} != baseline {expected.get('diff_count')}",
                file=sys.stderr,
            )
            return 1
    elif args.check and diffs:
        return 1

    return 1 if invalid_dex else 0


if __name__ == "__main__":
    raise SystemExit(main())
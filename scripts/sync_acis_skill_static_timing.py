#!/usr/bin/env python3
"""Import aCis staticHitTime / staticReuse flags into data/skills.json.

Source: ref/acis-382-stable/data/xml/skills/ (pin ref/acis-interlude-c6-pin.json).

Usage:
  python3 scripts/sync_acis_skill_static_timing.py [--check]
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data/skills.json"
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"


def local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def set_val(node: ET.Element, name: str) -> str | None:
    for item in node:
        if local(item.tag) == "set" and item.attrib.get("name") == name:
            v = (item.attrib.get("val") or "").strip()
            return v if v else None
    return None


def load_acis_flags() -> dict[int, dict[str, bool]]:
    out: dict[int, dict[str, bool]] = {}
    for path in sorted(ACIS_SKILLS.glob("*.xml")):
        root = ET.parse(path).getroot()
        for node in root:
            if local(node.tag) != "skill":
                continue
            sid = int(node.attrib["id"])
            flags: dict[str, bool] = {}
            if set_val(node, "staticReuse") == "true":
                flags["staticReuse"] = True
            if set_val(node, "staticHitTime") == "true":
                flags["staticHitTime"] = True
            if flags:
                out[sid] = flags
    return out


def main() -> int:
    check = "--check" in sys.argv
    if not SKILLS_JSON.is_file():
        raise SystemExit(f"missing {SKILLS_JSON}")
    acis = load_acis_flags()
    with SKILLS_JSON.open(encoding="utf-8") as f:
        doc = json.load(f)
    skills = doc.get("skills")
    if not isinstance(skills, list):
        raise SystemExit("skills.json missing skills array")

    gaps: list[str] = []
    changed = False
    for row in skills:
        sid = int(row.get("skillId") or 0)
        want = acis.get(sid, {})
        for key in ("staticReuse", "staticHitTime"):
            expected = bool(want.get(key))
            have = bool(row.get(key))
            if expected != have:
                gaps.append(f"{sid}: {key} want {expected} have {have}")
                if not check:
                    if expected:
                        row[key] = True
                    elif key in row:
                        del row[key]
                    changed = True

    if check:
        if gaps:
            print("ACIS STATIC TIMING GAPS:", file=sys.stderr)
            for g in gaps[:50]:
                print(f"  - {g}", file=sys.stderr)
            if len(gaps) > 50:
                print(f"  … and {len(gaps) - 50} more", file=sys.stderr)
            return 1
        print("OK: skills.json staticReuse/staticHitTime match pinned aCis XML")
        return 0

    if not changed:
        print("OK: no changes")
        return 0
    SKILLS_JSON.write_text(json.dumps(doc, indent=2) + "\n", encoding="utf-8")
    print(f"patched {SKILLS_JSON} ({len(gaps)} field updates)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
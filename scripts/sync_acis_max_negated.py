#!/usr/bin/env python3
"""Import aCis <set name="maxNegated"> into data/skills.json (FIN-1046 dispel parity).

Pinned: ref/acis-382-stable/data/xml/skills/
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data" / "skills.json"
ACIS_SKILLS = ROOT / "ref" / "acis-382-stable/data/xml/skills"


def read_acis_sets() -> tuple[dict[int, int], dict[int, int]]:
    max_neg: dict[int, int] = {}
    power: dict[int, int] = {}
    for path in sorted(ACIS_SKILLS.glob("*.xml")):
        tree = ET.parse(path)
        for node in tree.getroot().findall("skill"):
            sid = node.get("id")
            if not sid:
                continue
            skill_id = int(sid)
            for s in node.findall("set"):
                name = s.get("name")
                val = (s.get("val") or "").strip()
                if not val or val.startswith("#"):
                    continue
                if name == "maxNegated":
                    try:
                        max_neg[skill_id] = int(val)
                    except ValueError:
                        print(f"WARN: skill {sid} bad maxNegated={val!r}", file=sys.stderr)
                elif name == "power":
                    try:
                        power[skill_id] = int(float(val))
                    except ValueError:
                        pass
    return max_neg, power


def main() -> int:
    check = "--check" in sys.argv
    negated, cancel_power = read_acis_sets()
    cancel_types = {"CANCEL", "WARRIOR_BANE", "MAGE_BANE", "CANCEL_DEBUFF"}
    if not SKILLS_JSON.is_file():
        print(f"ERROR: missing {SKILLS_JSON}", file=sys.stderr)
        return 1
    raw = json.loads(SKILLS_JSON.read_text(encoding="utf-8"))
    skills = raw.get("skills") or []
    by_id = {int(s["skillId"]): s for s in skills if "skillId" in s}
    changed = 0
    missing_catalog = []
    for sid, val in sorted(negated.items()):
        row = by_id.get(sid)
        if row is None:
            missing_catalog.append(sid)
            continue
        if row.get("maxNegatedEffects") != val:
            row["maxNegatedEffects"] = val
            changed += 1
    for sid, pwr in sorted(cancel_power.items()):
        row = by_id.get(sid)
        if row is None:
            continue
        acis_type = (row.get("acisSkillType") or "").strip().upper()
        if acis_type not in cancel_types:
            continue
        if row.get("effectPower") != pwr:
            row["effectPower"] = pwr
            changed += 1
    if missing_catalog:
        print(
            f"WARN: {len(missing_catalog)} aCis maxNegated skills absent from catalog "
            f"(first: {missing_catalog[:8]})",
            file=sys.stderr,
        )
    if check:
        if changed:
            print(f"FAIL: {changed} skills need maxNegatedEffects sync", file=sys.stderr)
            return 1
        print(f"OK: {len(negated)} aCis maxNegated rows match catalog")
        return 0
    if changed:
        SKILLS_JSON.write_text(json.dumps(raw, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        print(f"Updated maxNegatedEffects on {changed} skills")
    else:
        print("No maxNegatedEffects changes")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
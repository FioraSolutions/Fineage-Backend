#!/usr/bin/env python3
"""Sync aCis charge-family weapon gates and cast conditions into data/skills.json.

Charge-family rule: skills with numCharges/maxCharges sets or <player Charges="…"/> in <cond>.
Updates only those skill ids; weaponsAllowed → usingKinds, <cond> (no using) → castCondition.

Usage: gen_acis_charge_skill_gates.py [acis skills xml dir]
Default: ref/acis-382-stable/data/xml/skills
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

from acis_condition_parse import (
    cast_condition_from_skill,
    charge_family_ids,
    load_skill_bodies,
    weapons_allowed,
)

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data" / "skills.json"
DEFAULT_ACIS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "skills"


def main() -> None:
    skills_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_ACIS
    if not skills_dir.is_dir():
        raise SystemExit(f"aCis skills dir not found: {skills_dir}")

    charge_ids = set(charge_family_ids(skills_dir))
    bodies = load_skill_bodies(skills_dir)
    missing_xml = [sid for sid in charge_ids if sid not in bodies]
    if missing_xml:
        raise SystemExit(f"charge-family ids missing from aCis XML: {missing_xml}")

    raw = SKILLS_JSON.read_text()
    data = json.loads(raw)
    indent = 1 if raw.startswith("{\n \"") else 2

    updated = 0
    by_id = {int(s["skillId"]): s for s in data.get("skills", [])}

    catalog_charge_ids = sorted(charge_ids & by_id.keys())
    skipped = sorted(charge_ids - by_id.keys())
    if skipped:
        print(f"skip charge-family id(s) not in catalog: {skipped}")

    for sid in catalog_charge_ids:
        row = by_id[sid]
        skill_el = bodies[sid]
        kinds = weapons_allowed(skill_el)
        if kinds:
            row["usingKinds"] = kinds
        else:
            row.pop("usingKinds", None)

        tree = cast_condition_from_skill(skill_el)
        if tree:
            row["castCondition"] = tree
        else:
            row.pop("castCondition", None)
        updated += 1

    SKILLS_JSON.write_text(json.dumps(data, indent=indent, ensure_ascii=False) + "\n")
    print(
        f"updated {updated} charge-family skills (ids: {','.join(str(i) for i in catalog_charge_ids)}) "
        f"→ {SKILLS_JSON.name}"
    )


if __name__ == "__main__":
    main()
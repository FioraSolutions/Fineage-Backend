#!/usr/bin/env python3
"""Sync data/skills.json ``usingKinds`` from pinned aCis ``weaponsAllowed`` only.

- Skills with aCis ``weaponsAllowed`` → set ``usingKinds`` to that list (exact aCis spelling).
- Skills with no aCis ``weaponsAllowed`` → remove ``usingKinds`` (Mobius/guessed lists must not gate casts).

Does not touch ``castCondition``. Complements ``gen_acis_charge_skill_gates.py`` (charge family cond trees).

Usage: gen_acis_skill_weapon_lists.py [acis skills xml dir]
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

from acis_condition_parse import load_skill_bodies, weapons_allowed

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data" / "skills.json"
DEFAULT_ACIS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "skills"


def main() -> None:
    skills_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_ACIS
    if not skills_dir.is_dir():
        raise SystemExit(f"aCis skills dir not found: {skills_dir}")

    bodies = load_skill_bodies(skills_dir)
    raw = SKILLS_JSON.read_text()
    data = json.loads(raw)
    indent = 1 if raw.startswith("{\n \"") else 2

    updated = 0
    cleared = 0
    for row in data.get("skills", []):
        sid = int(row["skillId"])
        body = bodies.get(sid)
        kinds = weapons_allowed(body) if body is not None else []
        if kinds:
            if row.get("usingKinds") != kinds:
                row["usingKinds"] = kinds
                updated += 1
        elif "usingKinds" in row:
            del row["usingKinds"]
            cleared += 1

    SKILLS_JSON.write_text(json.dumps(data, indent=indent, ensure_ascii=False) + "\n")
    print(
        f"aCis weaponsAllowed → usingKinds: set/refresh {updated}, cleared {cleared} "
        f"→ {SKILLS_JSON.name}"
    )


if __name__ == "__main__":
    main()
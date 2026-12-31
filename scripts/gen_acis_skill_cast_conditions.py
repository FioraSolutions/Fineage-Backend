#!/usr/bin/env python3
"""Sync data/skills.json ``castCondition`` from pinned aCis ``<cond>`` (PR A scope).

- Clears Mobius-only castCondition when aCis has no ``<cond>`` (combat ids < 2000).
- Sets castCondition from aCis when ``should_regen_cast_condition`` (see acis_condition_parse).
- Does not touch ``usingKinds`` (use gen_acis_skill_weapon_lists.py). Skips PR B deferrals.

Usage: gen_acis_skill_cast_conditions.py [acis skills xml dir]
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

from acis_condition_parse import (
    cast_condition_blocks_from_skill,
    load_skill_bodies,
    should_regen_cast_condition,
)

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

    set_count = cleared = skipped = 0
    for row in data.get("skills", []):
        sid = int(row["skillId"])
        body = bodies.get(sid)
        if body is None:
            continue
        if not should_regen_cast_condition(body):
            skipped += 1
            continue

        blocks = cast_condition_blocks_from_skill(body)
        row.pop("castCondition", None)
        if blocks:
            if row.get("castConditionBlocks") != blocks:
                row["castConditionBlocks"] = blocks
                set_count += 1
        elif row.pop("castConditionBlocks", None) is not None:
            cleared += 1

    SKILLS_JSON.write_text(json.dumps(data, indent=indent, ensure_ascii=False) + "\n")
    print(
        f"aCis castCondition: set/refresh {set_count}, cleared {cleared}, "
        f"skipped (PR B defer) {skipped} → {SKILLS_JSON.name}"
    )


if __name__ == "__main__":
    main()
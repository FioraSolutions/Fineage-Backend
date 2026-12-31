#!/usr/bin/env python3
"""CI: aCis PR B cast gates — full <cond> import vs pinned XML + handwritten PR B goldens."""
from __future__ import annotations

import json
import sys
from pathlib import Path

from acis_condition_parse import cast_condition_blocks_from_skill, load_skill_bodies

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data" / "skills.json"
GOLDENS = ROOT / "tests/Fineage.Game.Tests/Fixtures/acis-cast-condition-goldens-pr-b.json"
ACIS_DIR = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "skills"


def main() -> int:
    errors: list[str] = []
    data = json.loads(SKILLS_JSON.read_text())
    by_id = {int(s["skillId"]): s for s in data.get("skills", [])}
    bodies = load_skill_bodies(ACIS_DIR)

    for sid, body in bodies.items():
        if sid not in by_id:
            continue
        expect = cast_condition_blocks_from_skill(body)
        got = by_id[sid].get("castConditionBlocks") or []
        if expect != got:
            errors.append(f"skill {sid}: castConditionBlocks != pinned aCis XML")

    if GOLDENS.is_file():
        gold = json.loads(GOLDENS.read_text())
        for entry in gold.get("skills", []):
            sid = int(entry["skillId"])
            row = by_id.get(sid)
            if row is None:
                errors.append(f"PR B golden skill {sid}: missing from skills.json")
                continue
            if (entry.get("castConditionBlocks") or []) != (row.get("castConditionBlocks") or []):
                errors.append(f"PR B golden skill {sid}: castConditionBlocks mismatch")

    if errors:
        print("check_acis_skill_cast_gates_pr_b.py FAIL:", file=sys.stderr)
        for e in errors[:40]:
            print(f"  {e}", file=sys.stderr)
        if len(errors) > 40:
            print(f"  … and {len(errors) - 40} more", file=sys.stderr)
        return 1

    n_gold = len(gold.get("skills", [])) if GOLDENS.is_file() else 0
    print(f"check_acis_skill_cast_gates_pr_b.py OK ({len(bodies)} aCis skills, {n_gold} PR B goldens)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
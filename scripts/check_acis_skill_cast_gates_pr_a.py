#!/usr/bin/env python3
"""CI: aCis PR A cast gates — usingKinds parity + castCondition goldens + regen scope.

Fails when data/skills.json drifts from pinned aCis for PR A scope or golden expectations.
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

from acis_condition_parse import (
    cast_condition_blocks_from_skill,
    load_skill_bodies,
    should_regen_cast_condition,
    weapons_allowed,
)

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data" / "skills.json"
GOLDENS = ROOT / "tests/Fineage.Game.Tests/Fixtures/acis-cast-condition-goldens-pr-a.json"
ACIS_DIR = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "skills"


def main() -> int:
    errors: list[str] = []
    data = json.loads(SKILLS_JSON.read_text())
    by_id = {int(s["skillId"]): s for s in data.get("skills", [])}
    bodies = load_skill_bodies(ACIS_DIR)

    for sid, body in bodies.items():
        if sid not in by_id:
            continue
        row = by_id[sid]
        expect_kinds = weapons_allowed(body)
        got_kinds = row.get("usingKinds") or []
        if got_kinds != expect_kinds:
            errors.append(
                f"skill {sid}: usingKinds {got_kinds!r} != aCis weaponsAllowed {expect_kinds!r}"
            )

    for sid, row in by_id.items():
        body = bodies.get(sid)
        if body is None or not should_regen_cast_condition(body):
            continue
        expect = cast_condition_blocks_from_skill(body)
        got = row.get("castConditionBlocks") or []
        if expect != got:
            errors.append(f"skill {sid}: castConditionBlocks drift (PR A/B regen scope)")

    if GOLDENS.is_file():
        gold = json.loads(GOLDENS.read_text())
        for entry in gold.get("skills", []):
            sid = int(entry["skillId"])
            row = by_id.get(sid)
            if row is None:
                errors.append(f"golden skill {sid}: missing from skills.json")
                continue
            if entry.get("usingKinds") != row.get("usingKinds"):
                errors.append(f"golden skill {sid}: usingKinds mismatch")
            gold_cc = entry.get("castCondition")
            gold_blocks = entry.get("castConditionBlocks")
            got_blocks = row.get("castConditionBlocks") or []
            if gold_blocks is not None:
                if got_blocks != gold_blocks:
                    errors.append(f"golden skill {sid}: castConditionBlocks mismatch")
            elif gold_cc is not None:
                if not got_blocks or got_blocks[0].get("condition") != gold_cc:
                    errors.append(f"golden skill {sid}: castCondition mismatch")
            elif got_blocks:
                errors.append(f"golden skill {sid}: unexpected castConditionBlocks")

    if errors:
        print("check_acis_skill_cast_gates_pr_a.py FAIL:", file=sys.stderr)
        for e in errors[:40]:
            print(f"  {e}", file=sys.stderr)
        if len(errors) > 40:
            print(f"  … and {len(errors) - 40} more", file=sys.stderr)
        return 1

    print(f"check_acis_skill_cast_gates_pr_a.py OK ({len(bodies)} aCis skills, {len(gold.get('skills', []))} goldens)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
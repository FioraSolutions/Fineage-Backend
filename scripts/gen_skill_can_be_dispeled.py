#!/usr/bin/env python3
"""Sync Mobius CT0 <canBeDispeled>false</canBeDispeled> into data/skills.json.

Usage: gen_skill_can_be_dispeled.py <mobius checkout>/L2J_Mobius_CT_0_Interlude
       (stats/skills under dist/game/data/stats/skills)
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))
import mobius_pin  # noqa: E402

SKILLS_JSON = ROOT / "data" / "skills.json"
SKILL_REL = "dist/game/data/stats/skills"


def undispellable_ids(skills_dir: Path) -> set[int]:
    ids: set[int] = set()
    for path in sorted(skills_dir.glob("*.xml")):
        text = path.read_text(encoding="utf-8", errors="replace")
        for m in re.finditer(r'<skill id="(\d+)".*?</skill>', text, re.S):
            block = m.group(0)
            if re.search(r"<canBeDispeled>\s*false\s*</canBeDispeled>", block, re.I) or re.search(
                r'<set name="canBeDispeled" val="false"', block, re.I
            ):
                ids.add(int(m.group(1)))
    return ids


def main() -> None:
    mobius = Path(sys.argv[1])
    skills_dir = mobius / SKILL_REL
    if not skills_dir.is_dir():
        skills_dir = mobius / "dist/game/data/stats/skills"
    mobius_pin.require_pinned_ct0(skills_dir, SKILL_REL)
    false_ids = undispellable_ids(skills_dir)
    raw = SKILLS_JSON.read_text(encoding="utf-8")
    data = json.loads(raw)
    indent = 1 if raw.startswith("{\n \"") else 2
    touched = 0
    cleared = 0
    for row in data["skills"]:
        sid = row["skillId"]
        want = sid in false_ids
        had = row.get("canBeDispeled") is False
        if want and not had:
            row["canBeDispeled"] = False
            touched += 1
        elif not want and had:
            row.pop("canBeDispeled", None)
            cleared += 1
    missing = sorted(false_ids - {r["skillId"] for r in data["skills"]})
    if missing:
        print(f"warning: {len(missing)} undispellable Mobius skills absent from skills.json: {missing[:20]}")
    SKILLS_JSON.write_text(json.dumps(data, indent=indent, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"canBeDispeled=false: Mobius={len(false_ids)} set={touched} cleared={cleared} ids={sorted(false_ids)}")


if __name__ == "__main__":
    main()
#!/usr/bin/env python3
"""Import aCis debuff land metadata for cubic action skills into data/cubics.json.

Source: ref/acis-382-stable/data/xml/skills/ (pin ref/acis-interlude-c6-pin.json).

Patches each row in cubics.json "actions":
  effectPower, effectType, levelDepend (and aligns activateRate with effectPower for debuffs).

Usage:
  sync_acis_cubic_land_meta.py [--check]
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CUBICS_JSON = ROOT / "data/cubics.json"
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sync_acis_debuff_land_meta import load_acis_skills  # noqa: E402


def main() -> int:
    check = "--check" in sys.argv
    if not CUBICS_JSON.is_file():
        raise SystemExit(f"missing {CUBICS_JSON}")
    acis = load_acis_skills()
    with CUBICS_JSON.open(encoding="utf-8") as f:
        cubics = json.load(f)
    actions = cubics.get("actions")
    if not isinstance(actions, list):
        raise SystemExit("cubics.json missing actions array")

    changed = False
    gaps: list[str] = []
    for action in actions:
        sid = int(action.get("skillId") or 0)
        if sid <= 0:
            continue
        meta = acis.get(sid)
        if meta is None:
            gaps.append(f"{sid}: missing from pinned aCis XML")
            continue
        ep = int(meta["effectPowers"][0])
        et = str(meta["effectType"] or "").strip().upper()
        ld = int(meta["levelDepend"])
        is_debuff = bool(action.get("debuff"))
        if is_debuff:
            if ep <= 0 or not et:
                gaps.append(f"{sid}: debuff cubic missing aCis effectPower/effectType")
        patch = {
            "effectPower": ep,
            "effectType": et,
            "levelDepend": ld,
        }
        if is_debuff:
            patch["activateRate"] = ep
        for key, val in patch.items():
            if action.get(key) != val:
                if check:
                    gaps.append(f"{sid}: {key} want {val!r} have {action.get(key)!r}")
                else:
                    action[key] = val
                    changed = True

    if gaps:
        print("CUBIC ACIS LAND META GAPS:", file=sys.stderr)
        for g in gaps:
            print(f"  - {g}", file=sys.stderr)
        return 1
    if check:
        print("OK: cubics.json cubic action land meta matches pinned aCis XML")
        return 0
    if not changed:
        print("OK: no changes")
        return 0
    CUBICS_JSON.write_text(json.dumps(cubics, indent=1) + "\n", encoding="utf-8")
    print(f"patched {CUBICS_JSON}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
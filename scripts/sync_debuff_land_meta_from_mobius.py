#!/usr/bin/env python3
"""Patch debuff land-rate metadata in data/skills.json from Mobius CT0 Interlude XML.

Source of truth: L2J_Mobius_CT_0_Interlude/dist/game/data/stats/skills/*.xml
(same parser as sync_skill_defs_from_mobius.py — value-level tables + toLevel).

Optional overrides: data/debuff-land-rate-overrides.json
  { "guaranteed": [ skillId, … ] }  → activateRate -1 (always land, no stat roll)

Usage:
  sync_debuff_land_meta_from_mobius.py /path/to/mobius/.../stats/skills
  sync_debuff_land_meta_from_mobius.py --check /path/to/skills   # CI: exit 1 if gaps remain
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data" / "skills.json"
OVERRIDES_JSON = ROOT / "data" / "debuff-land-rate-overrides.json"

# Import Mobius XML parser (non-destructive for unrelated skill fields).
sys.path.insert(0, str(Path(__file__).resolve().parent))
import sync_skill_defs_from_mobius as mobius  # noqa: E402


def load_overrides() -> set[int]:
    if not OVERRIDES_JSON.is_file():
        return set()
    data = json.loads(OVERRIDES_JSON.read_text())
    return {int(x) for x in data.get("guaranteed", [])}


def mobius_catalog_activate_rate(ms: dict) -> int:
    """Mobius Skill.java defaults activateRate to -1; calcEffectSuccess skips roll when -1 or basicProperty NONE."""
    ar = ms.get("activateRate")
    bp = (ms.get("basicProperty") or "").strip().upper()
    if ar is not None and int(ar) < 0:
        return -1
    if ar is not None and int(ar) == 0:
        return -1
    if not bp or bp == "NONE":
        return -1
    if ar is None:
        return -1
    return int(ar)


def patch_skill(row: dict, ms: dict, report: dict) -> bool:
    """Apply land-rate fields from Mobius row. Returns True if row changed."""
    changed = False
    sid = row["skillId"]
    levels = min(ms["levels"], len(row.get("levelData") or []) or ms["levels"])

    want_ar = mobius_catalog_activate_rate(ms)
    has_ar = "activateRate" in row and row.get("activateRate") is not None
    has_bp = bool((row.get("basicProperty") or "").strip())

    if want_ar == -1:
        if row.get("activateRate") != -1:
            row["activateRate"] = -1
            changed = True
            report.setdefault("guaranteed_mobius", []).append(sid)
        # Keep Mobius basicProperty when present (e.g. Anchor 1170 has MEN but omitted activateRate → -1).
        if ms.get("basicProperty"):
            bp = ms["basicProperty"].strip().upper()
            if bp != "NONE" and row.get("basicProperty") != bp:
                row["basicProperty"] = bp
                changed = True
    else:
        if not has_ar and row.get("activateRate") != want_ar:
            row["activateRate"] = want_ar
            changed = True
        if not has_bp and ms.get("basicProperty"):
            bp = ms["basicProperty"].strip().upper()
            if bp != "NONE" and row.get("basicProperty") != bp:
                row["basicProperty"] = bp
                changed = True
    if ms.get("lvlBonusRate") is not None and (row.get("lvlBonusRate") or 1) != ms["lvlBonusRate"]:
        row["lvlBonusRate"] = int(ms["lvlBonusRate"])
        changed = True
    if ms.get("trait"):
        tr = ms["trait"].strip().upper()
        if row.get("trait") != tr:
            row["trait"] = tr
            changed = True

    ml_table = ms.get("magicLevel")
    ldata = row.get("levelData") or []
    if ml_table and ldata:
        for i in range(min(levels, len(ldata))):
            if int(ldata[i].get("magicLevel") or 0) > 0:
                continue
            want = int(ml_table[i] if i < len(ml_table) else ml_table[-1])
            ldata[i]["magicLevel"] = want
            changed = True

    if changed:
        report.setdefault("patched", []).append(sid)
    return changed


def mark_guaranteed(row: dict, report: dict) -> None:
    sid = row["skillId"]
    if row.get("activateRate") != -1:
        row["activateRate"] = -1
        report.setdefault("guaranteed", []).append(sid)


def land_rate_gap(row: dict, guaranteed: set[int]) -> str | None:
    if not row.get("isDebuff"):
        return None
    sid = row["skillId"]
    if sid in guaranteed or row.get("activateRate") == -1:
        return None
    ar = row.get("activateRate")
    if ar is None or (isinstance(ar, int) and ar < 0):
        if ar is not None and ar < 0:
            return None
        return "missing activateRate"
    bp = (row.get("basicProperty") or "").strip()
    if not bp or bp.upper() == "NONE":
        return "missing basicProperty"
    ldata = row.get("levelData") or []
    if not ldata:
        return "missing levelData"
    for i, lv in enumerate(ldata):
        if int(lv.get("magicLevel") or 0) <= 0:
            return f"missing magicLevel level {i + 1}"
    return None


def main() -> int:
    check_only = False
    args = [a for a in sys.argv[1:] if a != "--check"]
    if "--check" in sys.argv[1:]:
        check_only = True
    if not args:
        print("usage: sync_debuff_land_meta_from_mobius.py [--check] <mobius-skills-dir>", file=sys.stderr)
        return 2

    src = Path(args[0])
    guaranteed = load_overrides()
    mob = mobius.parse_mobius_skills(src)

    raw = SKILLS_JSON.read_text()
    data = json.loads(raw)
    indent = 1 if raw.startswith("{\n \"") else 2
    report: dict = {"source": str(src), "guaranteed_override": sorted(guaranteed)}

    for row in data["skills"]:
        if not row.get("isDebuff"):
            continue
        sid = row["skillId"]
        if sid in guaranteed:
            if not check_only:
                mark_guaranteed(row, report)
            continue
        ms = mob.get(sid)
        if ms and not check_only:
            patch_skill(row, ms, report)

    gaps: list[dict] = []
    for row in data["skills"]:
        reason = land_rate_gap(row, guaranteed)
        if reason:
            gaps.append({"skillId": row["skillId"], "name": row.get("name"), "reason": reason})

    report["gaps"] = gaps
    report["patched"] = sorted(set(report.get("patched", [])))
    report["guaranteed"] = sorted(set(report.get("guaranteed", [])))

    if check_only:
        if gaps:
            print(json.dumps(report, indent=2))
            print(f"FAIL: {len(gaps)} debuff(s) missing land-rate metadata", file=sys.stderr)
            return 1
        print(f"OK: all debuffs have land-rate metadata ({len(guaranteed)} guaranteed overrides)")
        return 0

    SKILLS_JSON.write_text(json.dumps(data, indent=indent, ensure_ascii=False) + "\n")
    print(json.dumps(report, indent=2))
    if gaps:
        print(f"WARN: {len(gaps)} debuff(s) still missing metadata — add Mobius data or overrides", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
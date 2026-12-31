#!/usr/bin/env python3
"""Import aCis Interlude C6 DRAIN absorbPart/absorbAbs into data/skills.json levelData.

Pinned source: ref/acis-382-stable/data/xml/skills/ (ref/acis-interlude-c6-pin.json).

Removes Mobius HpDrain rows from data/skill-effects.json for catalogued acisSkillType=DRAIN skills.

Usage:
  sync_acis_drain_absorb.py
  sync_acis_drain_absorb.py --check
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data/skills.json"
EFFECTS_JSON = ROOT / "data/skill-effects.json"
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sync_acis_debuff_land_meta import resolve_val, skill_tables  # noqa: E402
from sync_debuff_land_meta_from_mobius import detect_indent  # noqa: E402


def load_acis_skill_elements() -> dict[int, ET.Element]:
    by_id: dict[int, ET.Element] = {}
    for path in sorted(ACIS_SKILLS.glob("*.xml")):
        if path.name == "SHA256SUMS.txt":
            continue
        root = ET.parse(path).getroot()
        for node in root:
            if node.tag.split("}")[-1] != "skill":
                continue
            by_id[int(node.get("id"))] = node
    return by_id


def float_val(v) -> float | None:
    if v is None:
        return None
    try:
        return float(v)
    except (TypeError, ValueError):
        return None


def int_val(v) -> int:
    if v is None:
        return 0
    try:
        return int(float(v))
    except (TypeError, ValueError):
        return 0


def extract_drain(skill: ET.Element) -> tuple[list[float], list[int]]:
    levels = int(skill.get("levels") or 1)
    tables = skill_tables(skill)
    sets = {s.get("name"): s.get("val") for s in skill.findall("set")}
    part_raw = sets.get("absorbPart")
    abs_raw = sets.get("absorbAbs")
    if part_raw is None:
        raise ValueError(f"aCis skill {skill.get('id')} DRAIN missing absorbPart")
    parts: list[float] = []
    abses: list[int] = []
    for i in range(levels):
        p = resolve_val(part_raw, tables, i)
        parts.append(float_val(p) if p is not None else 0.0)
        if abs_raw:
            a = resolve_val(abs_raw, tables, i)
            abses.append(int_val(a))
        else:
            abses.append(0)
    return parts, abses


def main() -> int:
    check = "--check" in sys.argv
    acis_by_id = load_acis_skill_elements()
    data = json.loads(SKILLS_JSON.read_text())
    drain_ids: set[int] = set()
    changed = False
    for row in data.get("skills") or []:
        if (row.get("acisSkillType") or "").strip().upper() != "DRAIN":
            continue
        sid = int(row["skillId"])
        drain_ids.add(sid)
        acis = acis_by_id.get(sid)
        if acis is None:
            print(f"ERROR: skill {sid} acisSkillType=DRAIN but missing from aCis XML", file=sys.stderr)
            return 1
        parts, abses = extract_drain(acis)
        ldata = row.get("levelData") or []
        if len(ldata) != len(parts):
            print(
                f"ERROR: skill {sid} levelData count {len(ldata)} != aCis levels {len(parts)}",
                file=sys.stderr,
            )
            return 1
        for i, lv in enumerate(ldata):
            if lv.get("absorbPart") != parts[i] or lv.get("absorbAbs", 0) != abses[i]:
                changed = True
            lv["absorbPart"] = parts[i]
            if abses[i] != 0:
                lv["absorbAbs"] = abses[i]
            elif "absorbAbs" in lv:
                del lv["absorbAbs"]
                changed = True

    effects = json.loads(EFFECTS_JSON.read_text())
    stripped = 0
    for eff in effects.get("skills") or []:
        sid = int(eff.get("skillId", 0))
        if sid not in drain_ids:
            continue
        before = len(eff.get("effects") or [])
        eff["effects"] = [e for e in eff.get("effects") or [] if e.get("name") != "HpDrain"]
        if len(eff["effects"]) < before:
            stripped += 1
            changed = True
        if not eff["effects"]:
            eff["_remove"] = True
    effects["skills"] = [e for e in effects.get("skills") or [] if not e.pop("_remove", False)]

    if check:
        if changed:
            print("data/skills.json or skill-effects.json stale; run sync_acis_drain_absorb.py", file=sys.stderr)
            return 1
        print(f"OK: {len(drain_ids)} DRAIN skills match aCis absorb metadata")
        return 0

    if changed:
        indent, _ = detect_indent(SKILLS_JSON.read_text())
        SKILLS_JSON.write_text(json.dumps(data, indent=indent, ensure_ascii=False) + "\n")
        indent_e, _ = detect_indent(EFFECTS_JSON.read_text())
        EFFECTS_JSON.write_text(json.dumps(effects, indent=indent_e, ensure_ascii=False) + "\n")
        print(f"Patched {len(drain_ids)} DRAIN skills; stripped HpDrain from {stripped} skill-effects rows")
    else:
        print("No changes")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
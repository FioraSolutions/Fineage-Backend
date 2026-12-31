#!/usr/bin/env python3
"""Sync skill-stat-effects.json for aCis vortex suite 1338-1343 from pinned XML <for> funcs."""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
STAT_JSON = ROOT / "data/skill-stat-effects.json"
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"
IDS = [1338, 1339, 1340, 1341, 1342, 1343]

STAT_MAP = {
    "runSpd": "runSpd",
    "pAtkSpd": "pAtkSpd",
    "mAtkSpd": "mAtkSpd",
    "accCombat": "accCombat",
    "fireRes": "fireRes",
    "waterRes": "waterRes",
    "windRes": "windRes",
    "holyRes": "holyRes",
    "darkRes": "darkRes",
    "cancelVuln": "cancelVuln",
    "debuffVuln": "debuffVuln",
    "MagicalMpConsumeRate": "magicalMpConsumeRate",
    "PhysicalMpConsumeRate": "physicalMpConsumeRate",
}

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sync_acis_debuff_land_meta import resolve_val, skill_tables  # noqa: E402


def load_skill(sid: int) -> ET.Element:
    for path in sorted(ACIS_SKILLS.glob("*.xml")):
        root = ET.parse(path).getroot()
        for node in root:
            if node.tag.split("}")[-1] == "skill" and int(node.get("id")) == sid:
                return node
    raise ValueError(f"skill {sid} not in aCis xml")


def funcs_from_xml(skill: ET.Element) -> list[dict]:
    levels = int(skill.get("levels") or 1)
    tables = skill_tables(skill)
    fr = skill.find("for")
    if fr is None:
        return []
    out: list[dict] = []
    for eff in fr.findall("effect"):
        if (eff.get("name") or "") != "ManaDamOverTime":
            continue
        for child in eff:
            tag = child.tag.split("}")[-1]
            stat = child.get("stat") or ""
            if stat not in STAT_MAP:
                continue
            raw_val = child.get("val")
            val = float(resolve_val(raw_val, tables, 0) or raw_val or 0)
            op = {
                "mul": "mul",
                "sub": "sub",
                "add": "add",
                "subDiv": "subDiv",
            }.get(tag)
            if not op:
                continue
            out.append({
                "stat": STAT_MAP[stat],
                "op": op,
                "values": [val] * levels,
            })
        break
    return out


def main() -> int:
    check = "--check" in sys.argv
    doc = json.loads(STAT_JSON.read_text())
    skills: list[dict] = doc["skills"]
    by_id = {int(s["skillId"]): s for s in skills}

    changed = False
    for sid in IDS:
        skill = load_skill(sid)
        want = {
            "skillId": sid,
            "name": skill.get("name") or "",
            "levels": int(skill.get("levels") or 1),
            "effects": funcs_from_xml(skill),
        }
        if sid not in by_id or by_id[sid] != want:
            changed = True
            if sid in by_id:
                by_id[sid].clear()
                by_id[sid].update(want)
            else:
                skills.append(want)
                by_id[sid] = want

    if check:
        if changed:
            print("skill-stat-effects.json stale for vortex suite; run sync_acis_vortex_stat_effects.py", file=sys.stderr)
            return 1
        return 0

    if changed:
        doc["skills"] = sorted(skills, key=lambda r: int(r["skillId"]))
        STAT_JSON.write_text(json.dumps(doc, indent=1) + "\n")
        print("updated skill-stat-effects.json vortex rows")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
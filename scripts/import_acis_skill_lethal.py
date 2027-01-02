#!/usr/bin/env python3
"""Import aCis lethal1/lethal2 into data/skill-combat.json (fullLethal=lethal2, halfLethal=lethal1).

Reads pinned ref/acis-382-stable/data/xml/skills/*.xml. Per-level tables become JSON arrays;
scalar values stay as integers.

Usage:
  python3 scripts/import_acis_skill_lethal.py [--check] [--write]
"""
from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"
COMBAT_JSON = ROOT / "data/skill-combat.json"
TABLE_REF = re.compile(r"#(\w+)")


def resolve_tables(skill: ET.Element) -> dict[str, list[str]]:
    out: dict[str, list[str]] = {}
    for tbl in skill.findall("table"):
        name = tbl.get("name")
        if not name:
            continue
        out[name] = (tbl.text or "").split()
    return out


def resolve_val(raw: str, tables: dict[str, list[str]], level_idx: int) -> int:
    raw = raw.strip()
    m = TABLE_REF.fullmatch(raw)
    if m:
        rows = tables.get("#" + m.group(1)) or tables.get(m.group(1))
        if not rows:
            raise ValueError(f"missing table {raw}")
        if level_idx >= len(rows):
            raise ValueError(f"table {raw} has {len(rows)} rows, need index {level_idx}")
        raw = rows[level_idx]
    return int(float(raw))


def parse_lethal(skill: ET.Element) -> tuple[int | list[int], int | list[int]] | None:
    levels = int(skill.get("levels", "1"))
    tables = resolve_tables(skill)

    def read(prop: str) -> int | list[int] | None:
        node = skill.find(f"set[@name='{prop}']")
        if node is None:
            return None
        val = node.get("val")
        if val is None:
            return None
        if TABLE_REF.match(val.strip()):
            return [resolve_val(val, tables, i) for i in range(levels)]
        scalar = int(float(val.strip()))
        return scalar

    l1, l2 = read("lethal1"), read("lethal2")
    if l1 is None and l2 is None:
        return None

    def norm(v: int | list[int] | None) -> int | list[int]:
        if v is None:
            return 0
        if isinstance(v, list):
            return v if any(x != 0 for x in v) else 0
        return v

    l1, l2 = norm(l1), norm(l2)
    if l1 == 0 and l2 == 0:
        return None
    return l1, l2


def acis_ss_boost_by_id() -> dict[int, float]:
    out: dict[int, float] = {}
    for xml in sorted(ACIS_SKILLS.glob("*.xml")):
        root = ET.parse(xml).getroot()
        for skill in root.iter("skill"):
            node = skill.find("set[@name='SSBoost']")
            if node is None:
                continue
            val = node.get("val")
            if val is None:
                continue
            out[int(skill.get("id"))] = float(val.strip())
    return out


def acis_lethal_by_id() -> dict[int, tuple[int | list[int], int | list[int]]]:
    out: dict[int, tuple[int | list[int], int | list[int]]] = {}
    for xml in sorted(ACIS_SKILLS.glob("*.xml")):
        root = ET.parse(xml).getroot()
        for skill in root.iter("skill"):
            sid = int(skill.get("id"))
            parsed = parse_lethal(skill)
            if parsed:
                out[sid] = parsed
    return out


def json_val(v: int | list[int]) -> int | list[int]:
    if isinstance(v, list) and len(v) == 1:
        return v[0]
    return v


def main() -> int:
    flags = {a for a in sys.argv[1:] if a.startswith("--")}
    acis = acis_lethal_by_id()
    ss_boost = acis_ss_boost_by_id()
    raw = COMBAT_JSON.read_text(encoding="utf-8")
    doc = json.loads(raw)
    drift: list[str] = []
    for row in doc["skills"]:
        sid = row["skillId"]
        if sid in ss_boost:
            want_ss = ss_boost[sid]
            cur_ss = float(row.get("ssBoost", 0) or 0)
            if abs(want_ss - cur_ss) > 1e-6:
                drift.append(f"{sid} {row.get('name')}: ssBoost {cur_ss}->{want_ss}")
        if sid not in acis:
            continue
        l1, l2 = acis[sid]
        want_half = json_val(l1)
        want_full = json_val(l2)
        cur_half = row.get("halfLethal", 0)
        cur_full = row.get("fullLethal", 0)
        if want_half != cur_half or want_full != cur_full:
            drift.append(f"{sid} {row.get('name')}: half {cur_half}->{want_half} full {cur_full}->{want_full}")

    print(f"acis lethal rows: {len(acis)}, combat skills checked: {len(doc['skills'])}, drift: {len(drift)}")
    for line in drift[:40]:
        print(f"  {line}")
    if len(drift) > 40:
        print(f"  ... {len(drift) - 40} more")

    if "--check" in flags or "--write" not in flags:
        return 1 if drift else 0

    by_id = {r["skillId"]: r for r in doc["skills"]}
    for sid, boost in ss_boost.items():
        if sid not in by_id:
            continue
        by_id[sid]["ssBoost"] = boost
    for sid, (l1, l2) in acis.items():
        if sid not in by_id:
            continue
        row = by_id[sid]
        if l1:
            row["halfLethal"] = json_val(l1)
        else:
            row.pop("halfLethal", None)
        if l2:
            row["fullLethal"] = json_val(l2)
        else:
            row.pop("fullLethal", None)
    COMBAT_JSON.write_text(json.dumps(doc, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"wrote {COMBAT_JSON.name}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
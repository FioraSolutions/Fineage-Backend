#!/usr/bin/env python3
"""Refresh ``using`` on data/skill-passives.json effects from aCis passive <for> funcs."""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

from acis_condition_parse import tag, ACIS_WEAPON_KINDS

ROOT = Path(__file__).resolve().parent.parent
PASSIVES_JSON = ROOT / "data" / "skill-passives.json"
DEFAULT_ACIS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "skills"
OPS = frozenset({"add", "sub", "mul", "set", "basemul"})


def parse_kinds(using_el: ET.Element | None) -> list[str] | None:
    if using_el is None:
        return None
    raw = using_el.get("kind") or using_el.get("val") or ""
    kinds = [k.strip().upper() for k in raw.split(",") if k.strip()]
    allowed = ACIS_WEAPON_KINDS | {"LIGHT", "HEAVY", "MAGIC"}
    unknown = [k for k in kinds if k not in allowed]
    if unknown:
        raise ValueError(f"unknown kind(s) {unknown}")
    return kinds or None


def funcs_from_acis(skill: ET.Element) -> list[dict]:
    out: list[dict] = []
    for node in skill.findall("for"):
        for child in node:
            t = tag(child)
            if t not in OPS:
                continue
            stat = child.get("stat")
            if not stat:
                continue
            using = None
            for sub in child:
                if tag(sub) == "using":
                    using = parse_kinds(sub)
                    break
                if tag(sub) in ("and", "or"):
                    for sub2 in sub:
                        if tag(sub2) == "using":
                            using = parse_kinds(sub2)
                            break
            out.append(
                {
                    "op": "mul" if t == "basemul" else t,
                    "stat": stat,
                    "using": using,
                }
            )
    return out


def load_passive_skills(skills_dir: Path) -> dict[int, ET.Element]:
    bodies: dict[int, ET.Element] = {}
    for path in sorted(skills_dir.glob("*.xml")):
        root = ET.parse(path).getroot()
        for node in root.findall("skill"):
            for s in node.findall("set"):
                if s.get("name") == "operateType" and s.get("val") == "OP_PASSIVE":
                    bodies[int(node.get("id"))] = node
                    break
    return bodies


def main() -> None:
    skills_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_ACIS
    bodies = load_passive_skills(skills_dir)
    raw = PASSIVES_JSON.read_text()
    data = json.loads(raw)
    changed = 0
    for row in data.get("skills", []):
        sid = int(row["skillId"])
        skill = bodies.get(sid)
        if skill is None:
            continue
        acis_funcs = funcs_from_acis(skill)
        for eff in row.get("effects") or []:
            stat = eff.get("stat")
            op = eff.get("op")
            match = next(
                (f for f in acis_funcs if f["stat"] == stat and f["op"] == op and f["using"]),
                None,
            )
            if not match:
                continue
            want = match["using"]
            if eff.get("using") != want:
                eff["using"] = want
                changed += 1
    PASSIVES_JSON.write_text(json.dumps(data, indent=1, ensure_ascii=False) + "\n")
    print(f"updated {changed} passive effect using-kinds → {PASSIVES_JSON.name}")


if __name__ == "__main__":
    main()
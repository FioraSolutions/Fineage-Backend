#!/usr/bin/env python3
"""Import aCis 382 skill reflect metadata into data/skills.json (PR A #1536).

Patches every skills.json row with:
  - acisSkillType (required in aCis XML)
  - canBeReflected (default true when omitted in XML)
  - acisCastRange (aCis <castRange>; -1 when the datapack omits it, matching aCis aura/AoE defaults)

Usage:
  sync_acis_skill_reflect_meta.py [--check]
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data/skills.json"
PIN_JSON = ROOT / "ref/acis-interlude-c6-pin.json"

sys.path.insert(0, str(Path(__file__).resolve().parent))
import sync_skill_defs_from_mobius as mobius  # noqa: E402
from sync_acis_debuff_land_meta import get_set, load_acis_skills, parse_bool, parse_num  # noqa: E402
from sync_debuff_land_meta_from_mobius import detect_indent  # noqa: E402

REFLECT_KEYS = frozenset({"acisSkillType", "canBeReflected", "acisCastRange"})


def reflect_slice(skill: dict) -> dict:
    out = {"skillId": skill["skillId"]}
    for key in REFLECT_KEYS:
        if key in skill:
            out[key] = skill[key]
    return out


def parse_reflect_row(acis: dict, node) -> dict:
    skill_type = (acis.get("skillType") or "").strip().upper()
    if not skill_type:
        raise SystemExit(f"aCis skill {acis['skillId']} has no skillType")
    cbr_raw = get_set(node, "canBeReflected")
    can_reflect = True if cbr_raw is None else parse_bool(cbr_raw)
    cr_raw = get_set(node, "castRange")
    if cr_raw is None:
        acis_cast = -1
    else:
        n = parse_num(cr_raw)
        acis_cast = int(n) if n is not None else -1
    return {
        "acisSkillType": skill_type,
        "canBeReflected": can_reflect,
        "acisCastRange": acis_cast,
    }


def load_acis_nodes() -> dict[int, object]:
  import xml.etree.ElementTree as ET
  skills_dir = ROOT / "ref/acis-382-stable/data/xml/skills"
  nodes: dict[int, object] = {}
  for path in sorted(skills_dir.glob("*.xml")):
      if path.name == "SHA256SUMS.txt":
          continue
      root = ET.parse(path).getroot()
      for node in root:
          if node.tag.split("}")[-1] != "skill":
              continue
          sid = int(node.get("id") or 0)
          nodes[sid] = node
  return nodes


def run_patch(check: bool) -> int:
    if not PIN_JSON.is_file():
        raise SystemExit(f"missing pin {PIN_JSON}")
    acis_by_id = load_acis_skills()
    nodes = load_acis_nodes()
    raw = SKILLS_JSON.read_text()
    catalog = json.loads(raw)
    skills = catalog.get("skills") or []

    indent, obj_indent = detect_indent(raw)
    updated: dict[int, dict] = {}
    missing_acis: list[int] = []

    for row in skills:
        sid = int(row["skillId"])
        acis = acis_by_id.get(sid)
        node = nodes.get(sid)
        if not acis or node is None:
            missing_acis.append(sid)
            continue
        merged = json.loads(json.dumps(row))
        before = reflect_slice(merged)
        merged.update(parse_reflect_row(acis, node))
        after = reflect_slice(merged)
        if before != after:
            updated[sid] = merged

    if missing_acis:
        raise SystemExit(
            f"{len(missing_acis)} skills.json ids missing from aCis 382 datapack: {missing_acis[:30]}"
        )

    if check:
        if updated:
            print(f"check failed: {len(updated)} skills need aCis reflect metadata sync", file=sys.stderr)
            return 1
        return 0

    if not updated:
        print("no aCis reflect metadata changes")
        return 0

    new_raw = mobius.replace_skill_objects(raw, updated, indent, obj_indent)
    SKILLS_JSON.write_text(new_raw)
    print(f"patched {len(updated)} skills with aCis reflect metadata (skillType, canBeReflected, acisCastRange)")
    return 0


def main() -> int:
    check = "--check" in sys.argv
    return run_patch(check=check)


if __name__ == "__main__":
    raise SystemExit(main())
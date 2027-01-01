#!/usr/bin/env python3
"""Emit data/acis-skill-effect-stack.json from pinned aCis skill XML (stackType + stackOrder).

First <for><effect> per skill matches aCis CharEffectList.doesStack (effectTemplates.get(0)).
Table refs (#stackOrder, etc.) resolve per rank like the gameserver datapack.

Usage: gen_acis_skill_effect_stack.py [acis skills xml dir]
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_ACIS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "skills"
OUT = ROOT / "data" / "acis-skill-effect-stack.json"

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sync_acis_debuff_land_meta import (  # noqa: E402
    get_set,
    parse_effects,
    resolve_val,
    skill_level_count,
    skill_tables,
)


def stack_meta_for_effect(eff: ET.Element, tables: dict[str, list[str]], level_idx: int) -> tuple[str, float]:
    raw_type = (eff.get("stackType") or "").strip()
    stack_type = raw_type if raw_type else "none"
    raw_order = eff.get("stackOrder")
    if raw_order is None or not str(raw_order).strip():
        order = 0.0
    else:
        v = resolve_val(str(raw_order).strip(), tables, level_idx)
        order = float(v) if v is not None else 0.0
    return stack_type, order


def main() -> None:
    skills_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_ACIS
    if not skills_dir.is_dir():
        raise SystemExit(f"aCis skills dir not found: {skills_dir}")

    by_id: dict[str, dict] = {}
    for path in sorted(skills_dir.glob("*.xml")):
        if path.name == "SHA256SUMS.txt":
            continue
        root = ET.parse(path).getroot()
        for node in root:
            if node.tag.split("}")[-1] != "skill":
                continue
            sid = int(node.get("id") or 0)
            if sid <= 0:
                continue
            levels = skill_level_count(node)
            effects = parse_effects(node)
            if not effects:
                continue
            primary = effects[0]
            tables = skill_tables(node)
            skill_type = (get_set(node, "skillType") or "").upper()
            is_debuff = (get_set(node, "isDebuff") or "").strip().lower() in {"true", "1", "yes"}
            if not is_debuff and skill_type == "DEBUFF":
                is_debuff = True
            level_rows = []
            for i in range(levels):
                st, so = stack_meta_for_effect(primary, tables, i)
                level_rows.append({"stackType": st, "stackOrder": so})
            by_id[str(sid)] = {
                "effectName": primary.get("name") or "",
                "skillType": skill_type,
                "isDebuff": is_debuff,
                "levels": level_rows,
            }

    payload = {
        "generated": True,
        "source": "ref/acis-382-stable/data/xml/skills",
        "pin": "ref/acis-interlude-c6-pin.json",
        "skills": by_id,
    }
    OUT.write_text(json.dumps(payload, indent=2) + "\n")
    print(f"aCis skill effect stack: {len(by_id)} skills → {OUT.name}")


if __name__ == "__main__":
    main()
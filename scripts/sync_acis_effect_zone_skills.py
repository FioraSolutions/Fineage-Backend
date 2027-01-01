#!/usr/bin/env python3
"""Insert aCis NPC area skills used by EffectZone into data/skills.json (pinned 4100-4199.xml).

Skills: 4146 (3 levels), 4148 (12 levels). Sidecars (skill-effects, skill-dots, skill-stat-effects) already exist.

Usage:
  python3 scripts/sync_acis_effect_zone_skills.py
  python3 scripts/sync_acis_effect_zone_skills.py --check
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data/skills.json"
ACIS_FILE = ROOT / "ref/acis-382-stable/data/xml/skills/4100-4199.xml"
SYNC_IDS = (4146, 4148)

sys.path.insert(0, str(ROOT / "tools"))
import import_skills  # noqa: E402

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sync_acis_debuff_land_meta import apply_acis_meta, parse_acis_skill  # noqa: E402
from sync_acis_skill_reflect_meta import parse_reflect_row  # noqa: E402


def map_operate(raw: str | None) -> str:
    if not raw:
        return "A1"
    upper = raw.upper()
    if upper in {"OP_ACTIVE", "OP_PASSIVE"} or upper.startswith("A"):
        return "A1" if "ACTIVE" in upper or upper.startswith("A") else "P"
    return raw


def map_target(raw: str | None) -> str:
    if not raw:
        return "ONE"
    text = raw.upper()
    if text.startswith("TARGET_"):
        text = text[7:]
    return text if text else "ONE"


def parse_table(node: ET.Element, name: str) -> list[str] | None:
    for item in node:
        if import_skills.local(item.tag) == "table" and item.attrib.get("name") == name:
            text = (item.text or "").strip()
            return text.split() if text else None
    return None


def effect_time_seconds(node: ET.Element) -> int:
    fr = node.find("for")
    if fr is None:
        return 0
    tick_seconds = 5
    for eff in fr.findall("effect"):
        time = eff.get("time")
        if time and time.isdigit():
            return int(time)
        if (eff.get("name") or "").lower() == "damovertime":
            count = eff.get("count")
            ticks = int(count) if count and count.isdigit() else 1
            return ticks * tick_seconds
    return 0


def build_row(node: ET.Element) -> dict:
    base = import_skills.parse_skill(node)
    if base is None:
        raise SystemExit(f"failed to parse skill {node.get('id')}")
    sid = int(node.attrib["id"])
    levels = int(node.attrib.get("levels", "1"))

    operate = import_skills.skill_prop(node, "operateType")
    target = import_skills.skill_prop(node, "target")
    base["operateType"] = map_operate(operate)
    base["targetType"] = map_target(target)
    base["passive"] = base["operateType"].upper().startswith("P")

    magic = parse_table(node, "#magicLvl")
    stack = parse_table(node, "#stackOrder") or parse_table(node, "#abnormalLvl")
    abn_single = import_skills.skill_prop(node, "abnormalLvl")
    power_raw = import_skills.skill_prop(node, "power")
    skill_type = (import_skills.skill_prop(node, "skillType") or "").upper()
    lvl_depend = import_skills.skill_prop(node, "lvlDepend") or "0"

    abnormal_type = ""
    fr = node.find("for")
    if fr is not None:
        for eff in fr.findall("effect"):
            if eff.get("abnormal"):
                abnormal_type = eff.get("abnormal") or eff.get("stackType") or abnormal_type
            elif eff.get("stackType"):
                abnormal_type = eff.get("stackType") or abnormal_type

    t_seconds = effect_time_seconds(node)
    if t_seconds > 0:
        base["abnormalTimeSeconds"] = t_seconds

    for i, lv in enumerate(base["levelData"]):
        idx = i
        if magic and len(magic) > idx:
            lv["magicLevel"] = import_skills.num(magic[min(idx, len(magic) - 1)])
        elif import_skills.skill_prop(node, "magicLvl") and not str(import_skills.skill_prop(node, "magicLvl")).startswith("#"):
            lv["magicLevel"] = import_skills.num(import_skills.skill_prop(node, "magicLvl"))
        if stack and len(stack) > idx:
            lv["abnormalLevel"] = import_skills.num(stack[idx])
        elif abn_single and not abn_single.startswith("#"):
            lv["abnormalLevel"] = import_skills.num(abn_single)
        lv.setdefault("hitTimeMs", 0)
        lv.setdefault("coolTimeMs", 0)

    base["levelDepend"] = int(float(lvl_depend))
    if power_raw and power_raw.lstrip("-").isdigit():
        base["activateRate"] = int(power_raw)
    if abnormal_type:
        base["abnormalType"] = abnormal_type
    if (import_skills.skill_prop(node, "isDebuff") or "").lower() == "true":
        base["isDebuff"] = True

    acis = parse_acis_skill(node)
    apply_acis_meta(base, acis)
    base.update(parse_reflect_row(acis, node))
    return base


def load_templates() -> dict[int, dict]:
    root = ET.parse(ACIS_FILE).getroot()
    out: dict[int, dict] = {}
    for node in root:
        if import_skills.local(node.tag) != "skill":
            continue
        sid = int(node.attrib["id"])
        if sid not in SYNC_IDS:
            continue
        out[sid] = build_row(node)
    if set(out) != set(SYNC_IDS):
        raise SystemExit(f"expected skills {SYNC_IDS}, parsed {sorted(out)}")
    return out


def merge(templates: dict[int, dict]) -> list[dict]:
    data = json.loads(SKILLS_JSON.read_text(encoding="utf-8"))
    skills: list[dict] = data["skills"]
    by_id = {int(s["skillId"]): i for i, s in enumerate(skills)}
    for sid, row in sorted(templates.items()):
        if sid in by_id:
            skills[by_id[sid]] = row
        else:
            skills.append(row)
    skills.sort(key=lambda s: int(s["skillId"]))
    data["skills"] = skills
    return data


def verify_debuff_land_registry() -> None:
    reg = ROOT / "data/acis-effect-zone-debuff-skills.json"
    audit = ROOT / "data/debuff-land-rate-acis-audit.json"
    if not reg.is_file():
        raise SystemExit(f"missing {reg}")
    ids = {int(x) for x in json.loads(reg.read_text()).get("skillIds") or []}
    if ids != set(SYNC_IDS):
        raise SystemExit(f"{reg.name} skillIds {sorted(ids)} != sync ids {list(SYNC_IDS)}")
    audit_data = json.loads(audit.read_text())
    entries = audit_data.get("entries") or {}
    for sid in SYNC_IDS:
        row = entries.get(str(sid))
        if not row or row.get("recommendation") != "migrate_to_rolling_in_pr_b2":
            raise SystemExit(
                f"debuff-land-rate-acis-audit.json missing migrate_to_rolling_in_pr_b2 for skill {sid}"
            )


def main() -> None:
    check = "--check" in sys.argv
    templates = load_templates()
    merged = merge(templates)
    expected = json.dumps(merged, indent=2, ensure_ascii=False) + "\n"
    if check:
        actual = SKILLS_JSON.read_text(encoding="utf-8")
        if actual != expected:
            print("data/skills.json drifts from sync_acis_effect_zone_skills.py", file=sys.stderr)
            raise SystemExit(1)
        verify_debuff_land_registry()
        from sync_acis_skill_reflect_meta import reflect_slice  # noqa: E402

        for sid, row in templates.items():
            want = reflect_slice(row)
            for key in ("acisSkillType", "canBeReflected", "acisCastRange"):
                if want.get(key) != row.get(key):
                    raise SystemExit(f"skill {sid}: effect-zone sync missing reflect field {key!r}")
        print("effect zone skills 4146/4148 match aCis pin")
        return
    SKILLS_JSON.write_text(expected, encoding="utf-8")
    print(f"wrote skills {list(templates)} into {SKILLS_JSON}")


if __name__ == "__main__":
    main()
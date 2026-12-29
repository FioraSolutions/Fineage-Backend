#!/usr/bin/env python3
"""Import aCis Interlude C6 debuff land metadata into data/skills.json (PR B1 — no runtime change).

Pinned source: ref/acis-interlude-c6-pin.json (aCis_382_LATEST_STABLE XML under ref/acis-382-stable/data/xml/skills/).

Resolves aCis L2Skill.getEffectPower() / getEffectType() per rank for catalog fields used in PR B2.

Usage:
  sync_acis_debuff_land_meta.py [--check] [--diff-report PATH] [--audit-guaranteed]
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data/skills.json"
GUARANTEED_JSON = ROOT / "data/debuff-land-rate-guaranteed.json"
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"
PIN_JSON = ROOT / "ref/acis-interlude-c6-pin.json"
AUDIT_JSON = ROOT / "data/debuff-land-rate-acis-audit.json"

ACIS_META_KEYS = frozenset(
    {
        "levelDepend",
        "ignoreResists",
        "effectType",
        "effectPower",
        "landEffectTemplates",
        "element",
    }
)

ACIS_ELEMENT_NAMES = {
    1: "WIND",
    2: "FIRE",
    3: "WATER",
    4: "EARTH",
    5: "HOLY",
    6: "DARK",
}

sys.path.insert(0, str(Path(__file__).resolve().parent))
import sync_skill_defs_from_mobius as mobius  # noqa: E402
from sync_debuff_land_meta_from_mobius import detect_indent  # noqa: E402


def parse_num(text: str):
    try:
        v = float(text)
    except (TypeError, ValueError):
        return None
    if v == int(v):
        return int(v)
    return v


def skill_tables(node: ET.Element) -> dict[str, list[str]]:
    tables: dict[str, list[str]] = {}
    for tbl in node.findall("table"):
        name = tbl.get("name") or ""
        vals = (tbl.text or "").split()
        tables[name] = vals
        if name.startswith("#"):
            tables[name[1:]] = vals
        else:
            tables["#" + name] = vals
    return tables


def resolve_val(raw: str | None, tables: dict[str, list[str]], level_idx: int):
    if raw is None:
        return None
    raw = raw.strip()
    if not raw:
        return None
    if raw.startswith("#"):
        tbl = tables.get(raw) or tables.get(raw[1:])
        if not tbl:
            return None
        idx = min(level_idx, len(tbl) - 1)
        return parse_num(tbl[idx])
    return parse_num(raw)


def get_set(node: ET.Element, name: str) -> str | None:
    for child in node:
        if child.tag.split("}")[-1] != "set":
            continue
        if child.get("name") == name:
            return child.get("val")
    return None


def parse_bool(val: str | None) -> bool:
    if not val:
        return False
    return val.strip().lower() in {"true", "1", "yes"}


def parse_effects(node: ET.Element) -> list[ET.Element]:
    out: list[ET.Element] = []
    for child in node:
        tag = child.tag.split("}")[-1]
        if tag == "for":
            for eff in child:
                if eff.tag.split("}")[-1] == "effect":
                    out.append(eff)
    return out


def resolved_effect_power(
    effects: list[ET.Element],
    tables: dict[str, list[str]],
    level_idx: int,
    skill_type: str | None,
    power_raw: str | None,
    effect_power_raw: str | None,
) -> int:
    for eff in effects:
        ep = eff.get("effectPower")
        if ep:
            v = resolve_val(ep, tables, level_idx)
            if v is not None and v > 0:
                return int(v)
    if effect_power_raw:
        v = resolve_val(effect_power_raw, tables, level_idx)
        if v is not None and v > 0:
            return int(v)
    power = resolve_val(power_raw, tables, level_idx)
    st = (skill_type or "").upper()
    if st in {"PDAM", "MDAM"}:
        return 20
    if power is None or power <= 0 or power > 100:
        return 20
    return int(power)


def resolved_effect_type(
    effects: list[ET.Element],
    skill_type: str | None,
    effect_type_raw: str | None,
) -> str:
    for eff in effects:
        et = eff.get("effectType")
        if et:
            return et.strip().upper()
    if effect_type_raw:
        return effect_type_raw.strip().upper()
    st = (skill_type or "").upper()
    if st == "PDAM":
        return "STUN"
    if st == "MDAM":
        return "PARALYZE"
    return st


def template_rows(effects: list[ET.Element], tables: dict[str, list[str]], level_idx: int) -> list[dict]:
    rows: list[dict] = []
    for eff in effects:
        name = (eff.get("name") or "").strip()
        if not name:
            continue
        raw_ep = eff.get("effectPower")
        raw_et = eff.get("effectType")
        rep = {
            "name": name,
            "rawEffectPower": raw_ep,
            "rawEffectType": raw_et,
        }
        if raw_ep:
            v = resolve_val(raw_ep, tables, level_idx)
            rep["resolvedEffectPower"] = int(v) if v is not None and v > 0 else None
        else:
            rep["resolvedEffectPower"] = None
        rep["resolvedEffectType"] = raw_et.strip().upper() if raw_et else None
        rows.append(rep)
    return rows


def skill_level_count(node: ET.Element) -> int:
    raw = node.get("toLevel") or node.get("levels") or "1"
    n = parse_num(str(raw))
    return max(1, int(n)) if n is not None else 1


def parse_acis_skill(node: ET.Element) -> dict:
    sid = int(node.get("id") or 0)
    levels = skill_level_count(node)
    tables = skill_tables(node)
    effects = parse_effects(node)
    skill_type = get_set(node, "skillType")
    power_raw = get_set(node, "power")
    effect_power_raw = get_set(node, "effectPower")
    effect_type_raw = get_set(node, "effectType")
    lvl_depend_raw = get_set(node, "lvlDepend")
    lvl_depend = int(parse_num(lvl_depend_raw) or 0) if lvl_depend_raw is not None else 0
    ignore = parse_bool(get_set(node, "ignoreResists"))

    powers: list[int] = []
    types: list[str] = []
    templates_by_level: list[list[dict]] = []
    for i in range(levels):
        powers.append(
            resolved_effect_power(
                effects, tables, i, skill_type, power_raw, effect_power_raw
            )
        )
        types.append(resolved_effect_type(effects, skill_type, effect_type_raw))
        templates_by_level.append(template_rows(effects, tables, i))

    effect_type = types[0] if types else ""
    if any(t != effect_type for t in types):
        effect_type = types[0]  # store per-level via templates; headline type from rank 1

    element_val = get_set(node, "element")
    element_name = None
    if element_val:
        try:
            element_name = ACIS_ELEMENT_NAMES.get(int(element_val.strip()))
        except ValueError:
            element_name = None

    return {
        "skillId": sid,
        "levelDepend": lvl_depend,
        "ignoreResists": ignore,
        "effectType": effect_type,
        "effectPowers": powers,
        "landEffectTemplates": templates_by_level[0] if templates_by_level else [],
        "skillType": (skill_type or "").upper(),
        "isDebuff": parse_bool(get_set(node, "isDebuff")),
        "hasEffectChance": any(eff.get("chance") for eff in effects),
        "element": element_name,
    }


def load_acis_skills() -> dict[int, dict]:
    if not ACIS_SKILLS.is_dir():
        raise SystemExit(f"missing aCis skills dir {ACIS_SKILLS}")
    by_id: dict[int, dict] = {}
    for path in sorted(ACIS_SKILLS.glob("*.xml")):
        if path.name == "SHA256SUMS.txt":
            continue
        root = ET.parse(path).getroot()
        for node in root:
            if node.tag.split("}")[-1] != "skill":
                continue
            row = parse_acis_skill(node)
            by_id[row["skillId"]] = row
    return by_id


def load_guaranteed() -> set[int]:
    data = json.loads(GUARANTEED_JSON.read_text())
    return {int(x) for x in data.get("minusOneSkillIds", [])}


def apply_acis_meta(merged: dict, acis: dict) -> None:
    powers = acis["effectPowers"]
    if len(set(powers)) == 1:
        merged["effectPower"] = int(powers[0])
    else:
        merged["effectPower"] = [int(p) for p in powers]

    merged["effectType"] = acis["effectType"]
    merged["levelDepend"] = int(acis["levelDepend"])
    merged["ignoreResists"] = bool(acis["ignoreResists"])
    if acis["landEffectTemplates"]:
        merged["landEffectTemplates"] = acis["landEffectTemplates"]
    if acis.get("element"):
        merged["element"] = acis["element"]
    elif "element" in merged and not merged.get("element"):
        merged.pop("element", None)


def meta_slice(skill: dict) -> dict:
    out = {"skillId": skill["skillId"]}
    for key in ACIS_META_KEYS:
        if key in skill:
            out[key] = skill[key]
    return out


def acis_diff(before: dict, after: dict) -> list[str]:
    changes: list[str] = []
    for key in sorted(ACIS_META_KEYS):
        b, a = before.get(key), after.get(key)
        if b != a:
            changes.append(key)
    return changes


def audit_guaranteed(acis_by_id: dict[int, dict]) -> dict:
    minus = load_guaranteed()
    entries: dict[str, dict] = {}
    for sid in sorted(minus):
        acis = acis_by_id.get(sid)
        if not acis:
            entries[str(sid)] = {
                "missingInAcisDatapack": True,
                "recommendation": "keep_minus_one_until_acis_row_found",
            }
            continue
        rolls = acis["isDebuff"] and not acis["hasEffectChance"]
        entries[str(sid)] = {
            "acisSkillType": acis.get("skillType"),
            "acisEffectType": acis.get("effectType"),
            "acisLevelDepend": acis.get("levelDepend"),
            "acisEffectPowerRank1": acis["effectPowers"][0] if acis.get("effectPowers") else None,
            "acisUsesCalcSkillSuccessPath": rolls,
            "recommendation": (
                "migrate_to_rolling_in_pr_b2"
                if rolls and acis.get("effectType")
                else "keep_minus_one_special_effect_path"
            ),
        }
    return {"minusOneSkillIds": sorted(minus), "entries": entries}


def run_patch(check: bool, diff_report: Path | None, write_audit: bool) -> int:
    if not PIN_JSON.is_file():
        raise SystemExit(f"missing pin {PIN_JSON}")
    acis_by_id = load_acis_skills()
    raw = SKILLS_JSON.read_text()
    catalog = json.loads(raw)
    skills = catalog.get("skills") or []

    indent, obj_indent = detect_indent(raw)
    updated: dict[int, dict] = {}
    diffs: list[dict] = []

    for row in skills:
        if not row.get("isDebuff"):
            continue
        sid = int(row["skillId"])
        acis = acis_by_id.get(sid)
        if not acis:
            continue
        merged = json.loads(json.dumps(row))
        before = meta_slice(merged)
        apply_acis_meta(merged, acis)
        after = meta_slice(merged)
        if before != after:
            updated[sid] = merged
            diffs.append({"skillId": sid, "name": row.get("name"), "fields": acis_diff(before, after)})

    if write_audit:
        AUDIT_JSON.write_text(json.dumps(audit_guaranteed(acis_by_id), indent=2) + "\n")

    if diff_report:
        diff_report.write_text(json.dumps({"skillCount": len(diffs), "skills": diffs}, indent=2) + "\n")

    if check:
        if updated:
            print(f"check failed: {len(updated)} debuff skills need aCis metadata sync", file=sys.stderr)
            return 1
        return 0

    if not updated:
        print("no aCis debuff metadata changes")
        return 0

    new_raw = mobius.replace_skill_objects(raw, updated, indent, obj_indent)
    SKILLS_JSON.write_text(new_raw)
    print(f"patched {len(updated)} debuff skills with aCis land metadata")
    return 0


def main() -> int:
    check = "--check" in sys.argv
    write_audit = "--audit-guaranteed" in sys.argv
    diff_report: Path | None = None
    for i, arg in enumerate(sys.argv):
        if arg == "--diff-report" and i + 1 < len(sys.argv):
            diff_report = Path(sys.argv[i + 1])
    return run_patch(check=check, diff_report=diff_report, write_audit=write_audit or not check)


if __name__ == "__main__":
    raise SystemExit(main())
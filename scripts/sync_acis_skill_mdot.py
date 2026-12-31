#!/usr/bin/env python3
"""Import aCis ManaDamOverTime metadata into data/skill-mdots.json.

Pinned source: ref/acis-382-stable/data/xml/skills/

Strips Mobius ManaDamOverTime rows from data/skill-effects.json for synced skills.

Usage:
  sync_acis_skill_mdot.py
  sync_acis_skill_mdot.py --check
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
EFFECTS_JSON = ROOT / "data/skill-effects.json"
MDOTS_JSON = ROOT / "data/skill-mdots.json"
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"
VORTEX_IDS = frozenset(range(1338, 1344))
PR3A_IDS = frozenset({1001, 1283, 4140})
PR3B_IDS = frozenset({1102, 1210})
SYNCED_IDS = VORTEX_IDS | PR3A_IDS | PR3B_IDS
INFINITE_COUNT_HEX = 0x7FFFFFFF

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sync_acis_debuff_land_meta import resolve_val, skill_tables  # noqa: E402
from sync_debuff_land_meta_from_mobius import detect_indent  # noqa: E402


def load_acis_skills() -> dict[int, ET.Element]:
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


def parse_count(raw: str | None, tables: dict, level_idx: int) -> int:
    if not raw:
        return 1
    raw = raw.strip().lower()
    if raw.startswith("0x"):
        return int(raw, 16)
    v = resolve_val(raw, tables, level_idx)
    if v is None:
        return int(raw)
    return int(float(v))


def count_is_infinite(raw: str | None, tables: dict, level_idx: int) -> bool:
    if not raw:
        return False
    raw = raw.strip().lower()
    if raw.startswith("0x"):
        return int(raw, 16) >= INFINITE_COUNT_HEX
    v = resolve_val(raw, tables, level_idx)
    if v is None:
        try:
            return int(raw) >= INFINITE_COUNT_HEX
        except ValueError:
            return False
    return int(float(v)) >= INFINITE_COUNT_HEX


def extract_mdot(skill: ET.Element) -> dict:
    levels = int(skill.get("levels") or 1)
    tables = skill_tables(skill)
    fr = skill.find("for")
    if fr is None:
        raise ValueError(f"aCis skill {skill.get('id')} missing <for> ManaDamOverTime block")
    for eff in fr.findall("effect"):
        if (eff.get("name") or "") != "ManaDamOverTime":
            continue
        period_sec = int(resolve_val(eff.get("time"), tables, 0) or eff.get("time") or 1)
        counts: list[int] = []
        vals: list[float] = []
        infinite = False
        for i in range(levels):
            if count_is_infinite(eff.get("count"), tables, i):
                infinite = True
            counts.append(parse_count(eff.get("count"), tables, i))
            v = resolve_val(eff.get("val"), tables, i)
            vals.append(float(v) if v is not None else float(eff.get("val") or 0))
        if infinite and any(c < INFINITE_COUNT_HEX for c in counts):
            raise ValueError(f"aCis skill {skill.get('id')} mixed finite/infinite mdot counts")
        return {
            "periodSeconds": max(1, period_sec),
            "infinite": infinite,
            "counts": counts,
            "mpPerTick": vals,
        }
    raise ValueError(f"aCis skill {skill.get('id')} has no ManaDamOverTime effect")


def build_mdots(acis: dict[int, ET.Element]) -> list[dict]:
    out: list[dict] = []
    for sid in sorted(SYNCED_IDS):
        if sid not in acis:
            raise ValueError(f"missing aCis skill xml for {sid}")
        skill = acis[sid]
        md = extract_mdot(skill)
        row: dict = {
            "skillId": sid,
            "name": skill.get("name") or "",
            "periodSeconds": md["periodSeconds"],
            "mpPerTick": md["mpPerTick"],
        }
        if md["infinite"]:
            row["infinite"] = True
        else:
            row["counts"] = md["counts"]
        out.append(row)
    return out


def strip_effects(effects: list[dict]) -> bool:
    changed = False
    for row in effects:
        if row.get("skillId") not in SYNCED_IDS:
            continue
        before = len(row.get("effects") or [])
        row["effects"] = [e for e in row.get("effects") or [] if e.get("name") != "ManaDamOverTime"]
        if len(row["effects"]) != before:
            changed = True
    return changed


def main() -> int:
    check = "--check" in sys.argv
    acis = load_acis_skills()
    want_skills = build_mdots(acis)
    want_doc = {
        "reference": (
            "aCis Interlude C6 ManaDamOverTime from ref/acis-382-stable/data/xml/skills "
            "(L2Effect.java startEffectTask: first tick after periodSeconds, then every periodSeconds)."
        ),
        "skills": want_skills,
    }
    want_json = json.dumps(want_doc, indent=2) + "\n"

    if check:
        if not MDOTS_JSON.exists() or MDOTS_JSON.read_text() != want_json:
            print("data/skill-mdots.json stale; run sync_acis_skill_mdot.py", file=sys.stderr)
            return 1
        eff_root = json.loads(EFFECTS_JSON.read_text())
        effects = eff_root.get("effects") or eff_root.get("skills") or []
        for row in effects:
            sid = row.get("skillId")
            if sid not in SYNCED_IDS:
                continue
            for e in row.get("effects") or []:
                if e.get("name") == "ManaDamOverTime":
                    print(f"skill-effects.json still has ManaDamOverTime for {sid}", file=sys.stderr)
                    return 1
        return 0

    MDOTS_JSON.write_text(want_json)
    eff_root = json.loads(EFFECTS_JSON.read_text())
    key = "effects" if "effects" in eff_root else "skills"
    effects = eff_root[key]
    if strip_effects(effects):
        space, _ = detect_indent(EFFECTS_JSON.read_text())
        EFFECTS_JSON.write_text(json.dumps(eff_root, indent=space) + "\n")
    print(f"wrote {MDOTS_JSON} ({len(want_skills)} skills)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
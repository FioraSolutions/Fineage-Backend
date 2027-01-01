#!/usr/bin/env python3
"""Import aCis HealOverTime / ManaHealOverTime metadata into data/skill-hots.json.

Pinned source: ref/acis-382-stable/data/xml/skills/
Period: effect @time, else buffDuration/1000/count (DocumentBase.attachEffect), else 1s.

Usage:
  sync_acis_skill_hot.py
  sync_acis_skill_hot.py --check
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
HOTS_JSON = ROOT / "data/skill-hots.json"
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sync_acis_debuff_land_meta import resolve_val, skill_tables  # noqa: E402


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


def set_int(skill: ET.Element, tables: dict, name: str) -> int:
    for s in skill.findall("set"):
        if (s.get("name") or "") != name:
            continue
        raw = s.get("val")
        if raw is None:
            return 0
        v = resolve_val(raw, tables, 0)
        return int(float(v)) if v is not None else int(raw)
    return 0


def parse_count(raw: str | None, tables: dict, level_idx: int) -> int:
    if not raw:
        return 1
    v = resolve_val(raw, tables, level_idx)
    if v is None:
        return int(raw)
    return max(1, int(float(v)))


def parse_effect_period(
    eff: ET.Element, tables: dict, levels: int, buff_ms: int, counts: list[int]
) -> int:
    time_raw = eff.get("time")
    count0 = counts[0] if counts else 1
    if time_raw:
        return max(1, int(float(resolve_val(time_raw, tables, 0) or time_raw)))
    if buff_ms > 0:
        return max(1, (buff_ms // 1000) // count0)
    return 1


def extract_hot(skill: ET.Element) -> dict | None:
    levels = int(skill.get("levels") or 1)
    tables = skill_tables(skill)
    buff_ms = set_int(skill, tables, "buffDuration")
    fr = skill.find("for")
    if fr is None:
        return None
    parts: list[dict] = []
    for eff in fr.findall("effect"):
        name = eff.get("name") or ""
        if name not in ("HealOverTime", "ManaHealOverTime"):
            continue
        kind = "hp" if name == "HealOverTime" else "mp"
        counts: list[int] = []
        vals: list[float] = []
        for i in range(levels):
            counts.append(parse_count(eff.get("count"), tables, i))
            v = resolve_val(eff.get("val"), tables, i)
            vals.append(float(v) if v is not None else float(eff.get("val") or 0))
        period = parse_effect_period(eff, tables, levels, buff_ms, counts)
        parts.append({"kind": kind, "periodSeconds": period, "counts": counts, "perTick": vals})
    if not parts:
        return None
    period = parts[0]["periodSeconds"]
    counts = parts[0]["counts"]
    for p in parts[1:]:
        if p["periodSeconds"] != period or p["counts"] != counts:
            raise ValueError(
                f"aCis skill {skill.get('id')} HOT/MHOT effects disagree on period/count"
            )
    row: dict = {"periodSeconds": period, "counts": counts}
    for p in parts:
        key = "hpPerTick" if p["kind"] == "hp" else "mpPerTick"
        row[key] = p["perTick"]
    return row


def build_hots(acis: dict[int, ET.Element]) -> list[dict]:
    rows: list[dict] = []
    for sid in sorted(acis):
        skill = acis[sid]
        hot = extract_hot(skill)
        if hot is None:
            continue
        rows.append(
            {
                "skillId": sid,
                "name": skill.get("name") or "",
                **hot,
            }
        )
    return rows


def main() -> int:
    check = "--check" in sys.argv
    acis = load_acis_skills()
    want_skills = build_hots(acis)
    want_doc = {
        "reference": (
            "aCis Interlude C6 HealOverTime / ManaHealOverTime from ref/acis-382-stable/data/xml/skills "
            "(EffectHealOverTime.onActionTime / EffectManaHealOverTime.onActionTime; "
            "L2Effect.startEffectTask: first tick after periodSeconds, then every periodSeconds; "
            "DocumentBase.attachEffect period when @time omitted: buffDuration/1000/count or 1s)."
        ),
        "skills": want_skills,
    }
    want_json = json.dumps(want_doc, indent=2) + "\n"

    if check:
        if not HOTS_JSON.exists() or HOTS_JSON.read_text() != want_json:
            print("data/skill-hots.json stale; run sync_acis_skill_hot.py", file=sys.stderr)
            return 1
        return 0

    HOTS_JSON.write_text(want_json)
    print(f"wrote {HOTS_JSON} ({len(want_skills)} skills)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
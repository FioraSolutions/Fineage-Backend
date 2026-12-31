#!/usr/bin/env python3
"""Sync skill-passives.json (PR A) and optionally skill-stat-effects.json (PR B) from pinned aCis XML.

Single sync entry point; passives-only is the default for PR A.

Usage:
  sync_acis_skill_stat_funcs.py --check
  sync_acis_skill_stat_funcs.py --write
  sync_acis_skill_stat_funcs.py --check --include-stat-effects   # PR B
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"
PASSIVES_JSON = ROOT / "data/skill-passives.json"
STAT_EFFECTS_JSON = ROOT / "data/skill-stat-effects.json"

sys.path.insert(0, str(Path(__file__).resolve().parent))
from skill_stat_func_core import (  # noqa: E402
    SkillStatFuncError,
    collect_stat_funcs,
    effects_equal,
    is_passive_skill,
    load_acis_skill_index,
    normalize_effects_for_write,
    split_combat_and_base_stat_effects,
)

_TRAIT_VULN_OVERLAP = {
    "poison": "poisonVuln",
    "bleed": "bleedVuln",
    "stun": "stunVuln",
    "root": "rootVuln",
    "sleep": "sleepVuln",
    "derangement": "derangementVuln",
    "paralyze": "paralyzeVuln",
}


def _strip_trait_overlap(row: dict, effects: list[dict]) -> None:
    stats = {e.get("stat") for e in effects}
    traits = row.get("defenceTraits")
    if not isinstance(traits, dict):
        return
    for trait_key, vuln_stat in _TRAIT_VULN_OVERLAP.items():
        if vuln_stat in stats and trait_key in traits:
            del traits[trait_key]
    if not traits:
        row.pop("defenceTraits", None)


def sync_passives(check: bool, write: bool) -> int:
    acis = load_acis_skill_index(ACIS_SKILLS)
    doc = json.loads(PASSIVES_JSON.read_text())
    rows: list[dict] = doc["skills"]

    changed: list[int] = []
    blocked: list[tuple[int, str]] = []
    mobius_only: list[int] = []

    for row in rows:
        sid = int(row["skillId"])
        skill = acis.get(sid)
        if skill is None:
            mobius_only.append(sid)
            continue
        if not is_passive_skill(skill):
            blocked.append((sid, f"aCis operateType={operate_type(skill)!r} is not passive"))
            continue
        try:
            all_effects = normalize_effects_for_write(collect_stat_funcs(skill))
            want_combat, want_base = split_combat_and_base_stat_effects(all_effects)
        except SkillStatFuncError as e:
            blocked.append((sid, e.message))
            continue
        have_combat = row.get("effects") or []
        have_base = row.get("baseStatEffects") or []
        if effects_equal(have_combat, want_combat) and effects_equal(have_base, want_base):
            continue
        # aCis has no stat funcs (e.g. virtual Grade Penalty 4267) — keep Mobius/Fineage row as-is.
        if not want_combat and not want_base:
            continue
        changed.append(sid)
        if write:
            if want_combat:
                row["effects"] = want_combat
                _strip_trait_overlap(row, want_combat)
            elif "effects" in row:
                row["effects"] = []
            if want_base:
                row["baseStatEffects"] = want_base
            else:
                row.pop("baseStatEffects", None)

    if mobius_only:
        print(
            "MOBIUS_ONLY (unchanged — no row in pinned aCis XML):",
            sorted(mobius_only),
            file=sys.stderr,
        )

    if blocked:
        print("OUT_OF_SCOPE (unchanged — unsupported stat/op/condition or non-passive in aCis):", file=sys.stderr)
        for sid, reason in sorted(blocked)[:80]:
            print(f"  skill {sid}: {reason}", file=sys.stderr)
        if len(blocked) > 80:
            print(f"  ... and {len(blocked) - 80} more", file=sys.stderr)

    if changed:
        print(f"passives would change ({len(changed)} skills): {sorted(changed)}")
    else:
        print("passives: OK (in-scope rows match aCis)")

    if check and changed:
        return 1
    if write and changed:
        PASSIVES_JSON.write_text(json.dumps(doc, indent=1, ensure_ascii=False) + "\n")
        print(f"wrote {PASSIVES_JSON}")
    return 0


def operate_type(skill) -> str:
    from skill_stat_func_core import operate_type as ot

    return ot(skill)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--write", action="store_true")
    ap.add_argument("--include-stat-effects", action="store_true", help="PR B: also sync skill-stat-effects.json")
    args = ap.parse_args()
    if args.check == args.write:
        ap.error("specify exactly one of --check or --write")
    if not ACIS_SKILLS.is_dir():
        print(f"missing aCis skills dir {ACIS_SKILLS}", file=sys.stderr)
        return 2
    if args.include_stat_effects:
        print("PR B stat-effects sync is not implemented in this branch", file=sys.stderr)
        return 2
    return sync_passives(check=args.check, write=args.write)


if __name__ == "__main__":
    raise SystemExit(main())
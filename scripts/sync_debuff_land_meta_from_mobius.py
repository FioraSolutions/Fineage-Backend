#!/usr/bin/env python3
"""Patch debuff land-rate metadata in data/skills.json from Mobius CT0 Interlude XML.

Source of truth: L2J_Mobius_CT_0_Interlude/dist/game/data/stats/skills/*.xml
(same parser as sync_skill_defs_from_mobius.py — value-level tables + toLevel).

Registry: data/debuff-land-rate-guaranteed.json (minusOneSkillIds) — every activateRate:-1 must be listed.
Optional overrides: data/debuff-land-rate-overrides.json (legacy manual guaranteed list).

Surgical writes only (replace_skill_objects); never reformat the whole catalog.

Usage:
  sync_debuff_land_meta_from_mobius.py <mobius-skills-dir>
  sync_debuff_land_meta_from_mobius.py --check <mobius-skills-dir>
  sync_debuff_land_meta_from_mobius.py --verify-idempotent <mobius-skills-dir>
  sync_debuff_land_meta_from_mobius.py --content-diff-report <baseline.json> <mobius-dir>
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data" / "skills.json"
GUARANTEED_JSON = ROOT / "data/debuff-land-rate-guaranteed.json"
OVERRIDES_JSON = ROOT / "data/debuff-land-rate-overrides.json"

sys.path.insert(0, str(Path(__file__).resolve().parent))
import sync_skill_defs_from_mobius as mobius  # noqa: E402


def load_minus_one_registry() -> set[int]:
    ids: set[int] = set()
    if GUARANTEED_JSON.is_file():
        data = json.loads(GUARANTEED_JSON.read_text())
        ids.update(int(x) for x in data.get("minusOneSkillIds", []))
    if OVERRIDES_JSON.is_file():
        data = json.loads(OVERRIDES_JSON.read_text())
        ids.update(int(x) for x in data.get("guaranteed", []))
    return ids


def mobius_basic_property(ms: dict) -> str:
    return (ms.get("basicProperty") or "").strip().upper()


def mobius_activate_rates(ms: dict, skill_id: int) -> list[int] | None:
    """Per-level activateRate from Mobius, or None when omitted (not unresolved #ref)."""
    ref = ms.get("activateRateUnresolved")
    if ref:
        raise SystemExit(f"skill {skill_id}: unresolved Mobius table ref {ref!r} in activateRate")
    ar = ms.get("activateRate")
    if ar is None:
        return None
    if not isinstance(ar, list):
        raise SystemExit(f"skill {skill_id}: internal parser error — activateRate not a list")
    return [int(v) for v in ar]


def mobius_is_auto_guaranteed(ms: dict, rates: list[int] | None) -> bool:
    """Mobius calcEffectSuccess skips roll: rate omitted/0, or basicProperty NONE/omitted with no resist stat."""
    bp = mobius_basic_property(ms)
    if rates is None:
        return True
    if all(int(r) < 0 for r in rates):
        return True
    if all(int(r) == 0 for r in rates):
        return True
    if not bp or bp == "NONE":
        return True
    return False


def write_activate_rate(row: dict, rates: list[int] | None, guaranteed: bool) -> None:
    if guaranteed:
        row["activateRate"] = -1
        return
    if rates is None:
        row.pop("activateRate", None)
        return
    if len(set(rates)) == 1:
        row["activateRate"] = int(rates[0])
    else:
        row["activateRate"] = [int(r) for r in rates]


def current_activate_scalar(row: dict) -> int | None:
    ar = row.get("activateRate")
    if ar is None:
        return None
    if isinstance(ar, list):
        return int(ar[0]) if ar else None
    return int(ar)


def land_rate_gap(row: dict, minus_one: set[int]) -> str | None:
    if not row.get("isDebuff"):
        return None
    sid = row["skillId"]
    ar = row.get("activateRate")
    if sid in minus_one:
        if ar != -1:
            return f"skill {sid} must be activateRate -1 (pinned guaranteed registry)"
        return None
    if ar == -1:
        return f"skill {sid} activateRate -1 is not in debuff-land-rate-guaranteed.json"
    if ar is None:
        return "missing activateRate"
    bp = (row.get("basicProperty") or "").strip()
    if not bp or bp.upper() == "NONE":
        return "missing basicProperty"
    ldata = row.get("levelData") or []
    if not ldata:
        return "missing levelData"
    rates = ar if isinstance(ar, list) else [int(ar)] * len(ldata)
    for i, lv in enumerate(ldata):
        if int(lv.get("magicLevel") or 0) <= 0:
            return f"missing magicLevel level {i + 1}"
        if i < len(rates) and int(rates[i]) < 0:
            return f"invalid activateRate level {i + 1}"
    return None


def compute_patch(row: dict, ms: dict, minus_one: set[int]) -> dict | None:
    sid = row["skillId"]
    if ms.get("activateRateUnresolved"):
        raise SystemExit(
            f"skill {sid}: unresolved table ref {ms['activateRateUnresolved']!r} in activateRate "
            "(L2J_Mobius_CT_0_Interlude/dist/game/data/stats/skills/*.xml)"
        )
    rates = mobius_activate_rates(ms, sid)
    bp = mobius_basic_property(ms)
    guaranteed = sid in minus_one

    merged = json.loads(json.dumps(row))
    before = json.dumps(merged, sort_keys=True)

    if guaranteed:
        merged["activateRate"] = -1
        if bp and bp != "NONE":
            merged["basicProperty"] = bp
        else:
            merged.pop("basicProperty", None)
    else:
        if rates is None:
            return None
        if len(set(rates)) == 1:
            merged["activateRate"] = int(rates[0])
        else:
            merged["activateRate"] = [int(r) for r in rates]
        if bp and bp != "NONE":
            merged["basicProperty"] = bp

    if ms.get("lvlBonusRate") is not None:
        merged["lvlBonusRate"] = int(ms["lvlBonusRate"])
    if ms.get("trait"):
        merged["trait"] = ms["trait"].strip().upper()

    levels = min(ms["levels"], len(merged.get("levelData") or []) or ms["levels"])
    ml_table = ms.get("magicLevel")
    ldata = merged.get("levelData") or []
    if ml_table and ldata:
        for i in range(min(levels, len(ldata))):
            if int(ldata[i].get("magicLevel") or 0) > 0:
                continue
            ldata[i]["magicLevel"] = int(ml_table[i] if i < len(ml_table) else ml_table[-1])

    return merged if json.dumps(merged, sort_keys=True) != before else None


def detect_indent(raw: str) -> tuple[int, int]:
    """skills.json layout: 2-space inner indent, skill objects at 4 spaces under \"skills\"."""
    if '"skills": [' in raw:
        return 2, 4
    return 2, 2


def skill_land_meta_slice(skill: dict) -> dict:
    sid = skill["skillId"]
    out: dict = {"skillId": sid, "isDebuff": skill.get("isDebuff")}
    for key in ("activateRate", "basicProperty", "lvlBonusRate", "trait"):
        if key in skill:
            out[key] = skill[key]
    ml = [lv.get("magicLevel") for lv in skill.get("levelData") or []]
    if any(m is not None for m in ml):
        out["magicLevel"] = ml
    return out


def content_diff_report(baseline_path: Path, current: dict) -> dict:
    baseline = json.loads(baseline_path.read_text())
    base_by = {s["skillId"]: s for s in baseline["skills"]}
    cur_by = {s["skillId"]: s for s in current["skills"]}
    changed = []
    for sid in sorted(set(base_by) & set(cur_by)):
        b = skill_land_meta_slice(base_by[sid])
        c = skill_land_meta_slice(cur_by[sid])
        if b != c:
            changed.append({"skillId": sid, "before": b, "after": c})
    return {"changedSkills": len(changed), "skills": changed}


def main() -> int:
    check_only = False
    verify_idempotent = False
    content_report: Path | None = None
    args = []
    for a in sys.argv[1:]:
        if a == "--check":
            check_only = True
        elif a == "--verify-idempotent":
            verify_idempotent = True
        elif a == "--content-diff-report":
            continue
        else:
            args.append(a)
    if "--content-diff-report" in sys.argv[1:]:
        idx = sys.argv[1:].index("--content-diff-report")
        content_report = Path(sys.argv[1:][idx + 1])
        args = [a for a in args if a != str(content_report)]

    if not args:
        print(__doc__, file=sys.stderr)
        return 2

    src = Path(args[0])
    minus_one = load_minus_one_registry()
    mob = mobius.parse_mobius_skills(src)

    raw = SKILLS_JSON.read_text()
    data = json.loads(raw)
    indent, obj_indent = detect_indent(raw)

    updated: dict[int, dict] = {}
    for row in data["skills"]:
        if not row.get("isDebuff"):
            continue
        sid = row["skillId"]
        ms = mob.get(sid)
        if not ms:
            continue
        patched = compute_patch(row, ms, minus_one)
        if patched is not None:
            updated[sid] = patched

    if content_report:
        rep = content_diff_report(content_report, data if not updated else json.loads(
            mobius.replace_skill_objects(raw, updated, indent, obj_indent)
        ))
        print(json.dumps(rep, indent=2))
        return 0

    if not check_only and updated:
        raw = mobius.replace_skill_objects(raw, updated, indent, obj_indent)
        data = json.loads(raw)
        SKILLS_JSON.write_text(raw)

    if not check_only and verify_idempotent:
        second: dict[int, dict] = {}
        for row in data["skills"]:
            if not row.get("isDebuff"):
                continue
            ms = mob.get(row["skillId"])
            if not ms:
                continue
            patched = compute_patch(row, ms, minus_one)
            if patched is not None:
                second[row["skillId"]] = patched
        if second:
            print(f"FAIL: idempotent re-run would change {len(second)} skill(s): {sorted(second)}", file=sys.stderr)
            return 1
        print("OK: idempotent re-run produces zero further patches")

    gaps: list[dict] = []
    for row in data["skills"]:
        reason = land_rate_gap(row, minus_one)
        if reason:
            gaps.append({"skillId": row["skillId"], "name": row.get("name"), "reason": reason})

    if check_only:
        if gaps:
            print(json.dumps({"gaps": gaps}, indent=2))
            print(f"FAIL: {len(gaps)} debuff(s) missing land-rate metadata", file=sys.stderr)
            return 1
        print(f"OK: all debuffs have land-rate metadata ({len(minus_one)} pinned -1)")
        return 0

    report = {"patched": sorted(updated.keys()), "gaps": gaps, "minusOneRegistry": sorted(minus_one)}
    print(json.dumps(report, indent=2))
    if gaps:
        print(f"WARN: {len(gaps)} debuff(s) still missing metadata", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
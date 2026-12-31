#!/usr/bin/env python3
"""Verify bucket SET→MUL→ADD folding matches aCis XML order per stat (#1621).

Exits 0 when every in-catalog stat folds identically at sample inits; prints stats that need
ordered calculation (FoldOrderedStat / per-stat pipeline).

Also checks in-scope aCis passives + synced JSON rows for order attribute presence and the
Mobius/aCis convention set (0x10) < mul/basemul/addmul (0x30) < add/sub (0x40) within one skill stat.
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(Path(__file__).resolve().parent))

from skill_stat_func_core import (  # noqa: E402
    SkillStatFuncError,
    _func_tag,
    collect_stat_funcs,
    is_passive_skill,
    load_acis_skill_index,
    FUNC_TAGS,
)

ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"
PASSIVES = ROOT / "data/skill-passives.json"
STAT_EFFECTS = ROOT / "data/skill-stat-effects.json"
ORDER_SET = 0x10
ORDER_MUL = 0x30
ORDER_ADD = 0x40

# Keep in sync with Fineage.Game.SkillStatOrderCatalog (ordered fold runtime).
CATALOG_ORDERED_FOLD = frozenset(
    {
        "accCombat",
        "atkCountMax",
        "critRate",
        "mCritRate",
        "mDef",
        "pAtk",
        "pDef",
    }
)

OP_CHAR = {
    "set": "=",
    "mul": "m",
    "add": "a",
    "sub": "s",
    "basemul": "b",
    "addMul": "p",
    "subDiv": "v",
}


def fold_bucket(funcs: list[dict], init: float) -> float:
    sets: list[float] = []
    muls: list[float] = []
    adds: list[float] = []
    base_mul = 0.0
    for f in funcs:
        v = f["values"][0]
        op = f["op"]
        if op == "set":
            sets.append(v)
        elif op in ("mul", "addMul"):
            muls.append(v if op == "mul" else 1 - v / 100)
        elif op == "basemul":
            base_mul += v
        elif op in ("add", "sub"):
            adds.append(v if op == "add" else -v)
    val = init
    if sets:
        val = sets[-1]
    for m in muls:
        val *= m
    val += sum(adds)
    val += init * base_mul
    return val


def fold_sequential(funcs: list[dict], init: float) -> float:
    val = init
    ordered = sorted(funcs, key=lambda f: (f.get("order", 0), f.get("_seq", 0)))
    for f in ordered:
        v = f["values"][0]
        op = f["op"]
        if op == "set":
            val = v
        elif op == "mul":
            val *= v
        elif op == "addMul":
            val *= 1 - v / 100
        elif op == "add":
            val += v
        elif op == "sub":
            val -= v
        elif op == "basemul":
            val += init * v
    return val


def load_passive_funcs(acis_index: dict) -> list[dict]:
    doc = json.loads(PASSIVES.read_text())
    out: list[dict] = []
    seq = 0
    for row in doc.get("skills", []):
        sid = int(row["skillId"])
        skill = acis_index.get(sid)
        effects: list[dict]
        if skill is not None and is_passive_skill(skill):
            try:
                effects = collect_stat_funcs(skill)
            except SkillStatFuncError:
                effects = row.get("effects") or []
        else:
            effects = row.get("effects") or []
        for eff in effects:
            if "order" not in eff:
                continue  # Mobius-only / OUT_OF_SCOPE row not rebuilt from aCis
            out.append({**eff, "_skill": sid, "_seq": seq})
            seq += 1
    return out


def load_active_acis_funcs(acis_index: dict) -> list[dict]:
    doc = json.loads(STAT_EFFECTS.read_text())
    out: list[dict] = []
    seq = 10_000_000
    for row in doc.get("skills", []):
        sid = int(row["skillId"])
        skill = acis_index.get(sid)
        if skill is None or is_passive_skill(skill):
            continue
        try:
            effects = collect_stat_funcs(skill)
        except SkillStatFuncError:
            continue
        for eff in effects:
            out.append({**eff, "_skill": sid, "_seq": seq})
            seq += 1
    return out


def check_order_convention(skills_dir: Path) -> list[str]:
    errs: list[str] = []
    acis = load_acis_skill_index(skills_dir)
    for sid, sk in acis.items():
        if not is_passive_skill(sk):
            continue
        try:
            collect_stat_funcs(sk)
        except SkillStatFuncError:
            continue
        fr = sk.find("for")
        if fr is None:
            continue

        def walk(parent):
            for fn in list(parent):
                tag = _func_tag(fn)
                if tag in FUNC_TAGS:
                    yield fn
                elif fn.tag.split("}")[-1] == "effect":
                    yield from walk(fn)

        by_stat: dict[str, list[tuple[str, int]]] = {}
        for fn in walk(fr):
            op_tag = _func_tag(fn)
            raw = fn.get("order")
            if raw is None:
                errs.append(f"skill {sid}: <{fn.tag}> missing order attribute")
                continue
            order = int(raw, 16) if str(raw).strip().lower().startswith("0x") else int(raw)
            stat = fn.get("stat") or "?"
            by_stat.setdefault(stat, []).append((op_tag, order))
        for stat, ops in by_stat.items():
            sets = [o for t, o in ops if t == "set"]
            muls = [o for t, o in ops if t in ("mul", "basemul", "addmul", "subdiv")]
            adds = [o for t, o in ops if t in ("add", "sub")]
            if sets and muls and min(sets) >= min(muls):
                errs.append(f"skill {sid} stat {stat}: set order {min(sets)} not < mul {min(muls)}")
            if muls and adds and min(muls) >= min(adds):
                errs.append(f"skill {sid} stat {stat}: mul order {min(muls)} not < add {min(adds)}")
            if sets and adds and not muls and min(sets) >= min(adds):
                errs.append(f"skill {sid} stat {stat}: set order {min(sets)} not < add {min(adds)}")
    return errs


def main() -> int:
    conv = check_order_convention(ACIS_SKILLS)
    if conv:
        print("ORDER_CONVENTION:", file=sys.stderr)
        for e in conv[:50]:
            print(f"  {e}", file=sys.stderr)
        if len(conv) > 50:
            print(f"  ... {len(conv) - 50} more", file=sys.stderr)

    acis_index = load_acis_skill_index(ACIS_SKILLS)
    funcs = load_passive_funcs(acis_index) + load_active_acis_funcs(acis_index)
    by_stat: dict[str, list[dict]] = {}
    for f in funcs:
        by_stat.setdefault(f["stat"], []).append(f)

    mismatched: list[str] = []
    for stat, group in sorted(by_stat.items()):
        if len(group) < 2:
            continue
        ops = {f["op"] for f in group}
        if ops <= {"set"} or ops <= {"add"}:
            continue
        for init in (0.0, 1.0, 50.0, 100.0, 400.0):
            b = fold_bucket(group, init)
            s = fold_sequential(group, init)
            if abs(b - s) > 1e-6:
                mismatched.append(stat)
                break

    mismatched = sorted(set(mismatched))
    if mismatched:
        print("STATS_NEED_ORDERED_FOLD:", mismatched)
        uncovered = [s for s in mismatched if s not in CATALOG_ORDERED_FOLD]
        if uncovered:
            print("UNCOVERED_ORDERED_STATS (add to SkillStatOrderCatalog):", uncovered, file=sys.stderr)
            return 1
    else:
        print("STATS_NEED_ORDERED_FOLD: (none)")

    # basemul + mul same stat
    risky: list[str] = []
    for stat, group in by_stat.items():
        has_b = any(f["op"] == "basemul" for f in group)
        has_m = any(f["op"] == "mul" for f in group)
        if has_b and has_m:
            risky.append(stat)
    if risky:
        print("BASMUL_MUL_SAME_STAT:", sorted(set(risky)))

    return 1 if conv else 0


if __name__ == "__main__":
    raise SystemExit(main())
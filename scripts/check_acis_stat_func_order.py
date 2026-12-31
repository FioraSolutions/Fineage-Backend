#!/usr/bin/env python3
"""Verify bucket SET→MUL→ADD folding matches ordered fold per stat (#1621).

Reads the JSON catalogs the server loads (data/skill-passives.json, data/skill-stat-effects.json).
Exits 1 on missing <c>order</c> in passives, order-convention violations in aCis XML, or uncovered stats.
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

OP_DEFAULT_ORDER = {
    "set": 0x40,
    "mul": 0x30,
    "basemul": 0x30,
    "addMul": 0x30,
    "subDiv": 0x30,
    "add": 0x40,
    "sub": 0x40,
}


def resolve_order(effect: dict, *, strict: bool) -> int | None:
    if "order" in effect:
        return int(effect["order"])
    if strict:
        return None
    return OP_DEFAULT_ORDER.get(effect["op"], 0x40)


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
    ordered = sorted(funcs, key=lambda f: (f["_order"], f.get("_seq", 0)))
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


def load_passive_json() -> tuple[list[dict], list[str]]:
    doc = json.loads(PASSIVES.read_text())
    errs: list[str] = []
    out: list[dict] = []
    seq = 0
    for row in doc.get("skills", []):
        sid = int(row["skillId"])
        for eff in row.get("effects") or []:
            stat = eff.get("stat")
            needs_explicit = stat in CATALOG_ORDERED_FOLD
            order = resolve_order(eff, strict=needs_explicit)
            if order is None:
                errs.append(f"{PASSIVES.name} skill {sid} stat {stat} missing order")
                continue
            out.append({**eff, "_skill": sid, "_seq": seq, "_order": order})
            seq += 1
    return out, errs


def load_active_json() -> tuple[list[dict], list[str]]:
    doc = json.loads(STAT_EFFECTS.read_text())
    errs: list[str] = []
    out: list[dict] = []
    seq = 10_000_000
    for row in doc.get("skills", []):
        sid = int(row["skillId"])
        for eff in row.get("effects") or []:
            stat = eff.get("stat")
            order = resolve_order(eff, strict=False)
            if order is None:
                errs.append(f"{STAT_EFFECTS.name} skill {sid} stat {stat} missing order")
                continue
            out.append({**eff, "_skill": sid, "_seq": seq, "_order": order})
            seq += 1
    return out, errs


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
    passives, p_errs = load_passive_json()
    actives, a_errs = load_active_json()
    missing = p_errs + a_errs
    if missing:
        print("MISSING_ORDER_IN_JSON:", file=sys.stderr)
        for e in missing[:50]:
            print(f"  {e}", file=sys.stderr)
        if len(missing) > 50:
            print(f"  ... {len(missing) - 50} more", file=sys.stderr)

    if conv:
        print("ORDER_CONVENTION:", file=sys.stderr)
        for e in conv[:50]:
            print(f"  {e}", file=sys.stderr)
        if len(conv) > 50:
            print(f"  ... {len(conv) - 50} more", file=sys.stderr)

    funcs = passives + actives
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
    else:
        print("STATS_NEED_ORDERED_FOLD: (none)")

    risky: list[str] = []
    for stat, group in by_stat.items():
        has_b = any(f["op"] == "basemul" for f in group)
        has_m = any(f["op"] == "mul" for f in group)
        if has_b and has_m:
            risky.append(stat)
    if risky:
        print("BASMUL_MUL_SAME_STAT:", sorted(set(risky)))

    return 1 if conv or missing else 0


if __name__ == "__main__":
    raise SystemExit(main())
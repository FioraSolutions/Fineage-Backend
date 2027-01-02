#!/usr/bin/env python3
"""Bootstrap data/skill-passives.json from L2J Mobius CT0 Interlude passive (operateType P) skills.

Committed combat stat funcs are maintained from pinned aCis XML via
``scripts/sync_acis_skill_stat_funcs.py``. This generator keeps Mobius trait tables and
the passive skill inventory; ``<for>`` stat funcs use ``skill_stat_func_core`` (same parser as #1621 sync).

Usage: gen_skill_passives.py <mobius dist/game/data/stats/skills dir> > data/skill-passives.json

DefenceTrait / AttackTrait params (POISON/HOLD/…) are kept on defenceTraits / attackTraits so jewelry
resists (Queen Ant, Antharas, Zaken, Orfen, Core) are not dropped.
"""
from __future__ import annotations

import glob
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from skill_stat_func_core import (  # noqa: E402
    SkillStatFuncError,
    XML_OP_TO_JSON,
    collect_stat_funcs,
    normalize_effects_for_write,
    split_combat_and_base_stat_effects,
)

OPS = frozenset(XML_OP_TO_JSON)


def kinds_of(node: ET.Element) -> tuple[bool, list[str] | None, bool]:
    """Mobius skill-level cond: using kinds and resting only (matches pre-#1621 bootstrap)."""
    conds = [c for c in node if c.tag.split("}")[-1] not in OPS and c.tag.split("}")[-1] != "effect"]
    if not conds:
        return True, None, False
    kinds: list[str] | None = None
    resting = False
    for c in conds:
        tag = c.tag.split("}")[-1]
        if tag == "using" and c.get("kind"):
            kinds = [k.strip().upper() for k in c.get("kind", "").split(",")]
        elif tag == "player" and c.get("resting", "false").lower() == "true":
            resting = True
        elif tag == "player" and len(c.attrib) == 0:
            continue
        else:
            return False, None, False
    return True, kinds, resting


def resolve_table(tables: dict[str, list[str]], raw: str | None, levels: int) -> list[float] | None:
    if raw is None:
        return None
    raw = raw.strip()
    if raw.startswith("#"):
        vals = tables.get(raw)
        if not vals:
            return None
        return [float(vals[i] if i < len(vals) else vals[-1]) for i in range(levels)]
    try:
        v = float(raw)
    except ValueError:
        return None
    return [v] * levels


def trait_map(effect_node: ET.Element | None, tables: dict[str, list[str]], levels: int) -> dict | None:
    if effect_node is None:
        return None
    traits: dict[str, list[float]] = {}
    for child in list(effect_node):
        if child.tag.split("}")[-1] != "param":
            continue
        for key, raw in child.attrib.items():
            vals = resolve_table(tables, raw, levels)
            if vals is None:
                continue
            traits[key.lower()] = vals
    return traits or None


def mobius_tables(skill: ET.Element) -> dict[str, list[str]]:
    tables = {t.get("name") or "": (t.text or "").split() for t in skill.findall("table")}
    tables = {("#" + k if not k.startswith("#") else k): v for k, v in tables.items()}
    for k, v in list(tables.items()):
        if k.startswith("#"):
            tables[k[1:]] = v
    return tables


def merge_skill_gates(effects: list[dict], kinds: list[str] | None, resting: bool) -> None:
    for row in effects:
        if kinds and "using" not in row:
            row["using"] = kinds
        if resting and "resting" not in row:
            row["resting"] = True


out: list[dict] = []
skills_glob = sys.argv[1] + "/*.xml"
for f in sorted(glob.glob(skills_glob)):
    for sk in ET.parse(f).getroot().iter("skill"):
        sets = {s.get("name"): s.get("val") for s in sk.findall("set")}
        if sets.get("operateType") != "P":
            continue
        levels = int(sk.get("levels", "1"))
        tables = mobius_tables(sk)
        skill_cond: list[str] | None = None
        skill_resting = False
        cond = sk.find("cond")
        if cond is not None:
            ok, skill_cond, skill_resting = kinds_of(cond)
            if not ok:
                continue
        combat: list[dict] = []
        base: list[dict] = []
        fr = sk.find("for")
        defence = None
        attack = None
        if fr is not None:
            for parent in [fr] + list(fr.findall("effect")):
                ename = parent.get("name") if parent is not fr else None
                if ename == "DefenceTrait":
                    defence = trait_map(parent, tables, levels)
                    continue
                if ename == "AttackTrait":
                    attack = trait_map(parent, tables, levels)
                    continue
            try:
                all_effects = normalize_effects_for_write(collect_stat_funcs(sk))
                combat, base = split_combat_and_base_stat_effects(all_effects)
                merge_skill_gates(combat, skill_cond, skill_resting)
            except SkillStatFuncError:
                combat, base = [], []
        row: dict = {"skillId": int(sk.get("id")), "name": sk.get("name"), "levels": levels}
        if combat:
            row["effects"] = combat
        if base:
            row["baseStatEffects"] = base
        if defence:
            row["defenceTraits"] = defence
        if attack:
            row["attackTraits"] = attack
        out.append(row)

json.dump(
    {
        "reference": (
            "Mobius CT0 operateType P inventory + DefenceTrait/AttackTrait tables. Combat <for> funcs use "
            "skill_stat_func_core (aCis aliases/conditions). Production JSON is re-synced from pinned aCis XML "
            "via scripts/sync_acis_skill_stat_funcs.py. Rows without effects/traits are explicit no-op passives."
        ),
        "skills": out,
    },
    sys.stdout,
    indent=1,
)
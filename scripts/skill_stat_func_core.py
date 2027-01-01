#!/usr/bin/env python3
"""Shared aCis / Mobius skill <for> stat-func parsing (lock-step with SkillStatEffectCatalog.StatNames).

Extended later by #1623 (armor set base stats), #1624 (PvP/heal/race/skill mastery).
"""
from __future__ import annotations

import json
import re
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path

# Base attribute keys (SkillStatEffectCatalog.cs BaseStatNames) — separate JSON array baseStatEffects.
BASE_STAT_NAMES: frozenset[str] = frozenset({"str", "dex", "con", "int", "wit", "men"})

# Canonical Fineage stat keys (SkillStatEffectCatalog.cs StatNames).
CANONICAL_STAT_NAMES: frozenset[str] = frozenset(
    {
        "pAtk", "pDef", "mAtk", "mDef", "pAtkSpd", "mAtkSpd", "accCombat", "rEvas", "critRate",
        "runSpd", "regHp", "regMp", "regCp", "weightLimit", "maxLoad", "weightPenalty", "mCritRate", "mCritPower",
        "critDmg", "critDmgAdd", "critVuln", "blowRate", "lethalRate", "pSkillEvas",
        "pvpPhysDmg", "pvpPhysSkillsDmg", "pvpMagicalDmg", "pvpPhysSkillsDef",
        "defCritDamage", "defCritRate", "defCritRateAdd", "defCritDamageAdd", "critRatePos", "critDmgPos",
        "maxHp", "maxMp", "maxCp", "healEffect", "pReuse", "mReuse", "dReuse", "sDef", "rShld",
        "reflectDam", "reflectSkillPhysic", "reflectSkillMagic", "vengeancePdam", "vengeanceMdam", "absorbDam",
        "physicalMpConsumeRate", "magicalMpConsumeRate", "danceMpConsumeRate", "shieldDefAngle",
        "skillCritical", "skillCriticalProbability", "skillMastery", "atkCountMax", "powerAttackAngle", "pAtkRange",
        "breath", "fall", "cancelVuln", "debuffVuln", "bleedVuln", "poisonVuln", "stunVuln", "paralyzeVuln",
        "rootVuln", "sleepVuln", "derangementVuln", "holyPower", "firePower", "waterPower", "windPower",
        "earthPower", "darkPower", "darkRes", "holyRes", "fireRes", "waterRes", "windRes", "earthRes",
        "transDam", "manaShield", "transDamToPlayer", "cancel", "damageZoneVuln",
        "bowWpnVuln", "bluntWpnVuln", "daggerWpnVuln", "swordWpnVuln", "dualWpnVuln",
        "dualFistWpnVuln", "poleWpnVuln", "bigSwordWpnVuln", "bigBluntWpnVuln",
    }
)

WEAPON_VULN_STAT_NAMES: frozenset[str] = frozenset(
    {
        "bowWpnVuln",
        "bluntWpnVuln",
        "daggerWpnVuln",
        "swordWpnVuln",
        "dualWpnVuln",
        "dualFistWpnVuln",
        "poleWpnVuln",
        "bigSwordWpnVuln",
        "bigBluntWpnVuln",
    }
)

# aCis XML stat attribute → Fineage catalog key.
# #1624 A2: aCis gainHp → HealEffect (mul factor on healed amount, target's stat).
NPC_RACE_STAT_NAMES: frozenset[str] = frozenset(
    {
        "pAtk-insects",
        "pAtk-animals",
        "pAtk-plants",
        "pAtk-monsters",
        "pAtk-dragons",
        "pAtk-giants",
        "pAtk-magicCreature",
        "pDef-insects",
        "pDef-animals",
        "pDef-plants",
        "pDef-monsters",
        "pDef-dragons",
        "pDef-giants",
        "pDef-magicCreature",
    }
)

ACIS_STAT_ALIASES: dict[str, str] = {
    "gainHp": "healEffect",
    "STR": "str",
    "DEX": "dex",
    "CON": "con",
    "INT": "int",
    "WIT": "wit",
    "MEN": "men",
    "cAtk": "critDmg",
    "rCrit": "critRate",
    "cAtkAdd": "critDmgAdd",
    "cAtkPos": "critDmgPos",
    "maxLoad": "maxLoad",
    "PhysicalMpConsumeRate": "physicalMpConsumeRate",
    "MagicalMpConsumeRate": "magicalMpConsumeRate",
    "DanceMpConsumeRate": "danceMpConsumeRate",
}

SUPPORTED_XML_OPS: frozenset[str] = frozenset(
    {"add", "sub", "mul", "set", "basemul", "subdiv", "addmul"}
)


def _func_tag(fn: ET.Element) -> str:
    return fn.tag.split("}")[-1].lower()

# XML tag → JSON op (Fineage catalog / SkillStatEffectCatalog.Parse).
XML_OP_TO_JSON: dict[str, str] = {
    "add": "add",
    "sub": "sub",
    "mul": "mul",
    "set": "set",
    "basemul": "basemul",
    "subdiv": "subDiv",
    "addmul": "addMul",
}

FUNC_TAGS = set(XML_OP_TO_JSON)

# #1624 A1: parsed only via collect_stat_funcs_for_stats(..., PVP_DAMAGE_STAT_NAMES), not full passive collect.
PVP_DAMAGE_STAT_NAMES: frozenset[str] = frozenset({"pvpPhysDmg", "pvpPhysSkillsDmg", "pvpMagicalDmg"})


class SkillStatFuncError(Exception):
    def __init__(self, skill_id: int, message: str) -> None:
        super().__init__(f"skill {skill_id}: {message}")
        self.skill_id = skill_id
        self.message = message


def canonical_stat(raw: str | None) -> str:
    if not raw:
        return ""
    return ACIS_STAT_ALIASES.get(raw, raw)


def parse_order(raw: str | None, *, skill_id: int, context: str) -> int:
    if not raw:
        raise SkillStatFuncError(skill_id, f"missing order on {context}")
    raw = raw.strip().lower()
    if raw.startswith("0x"):
        return int(raw, 16)
    return int(raw)


def skill_tables(skill: ET.Element) -> dict[str, list[str]]:
    out: dict[str, list[str]] = {}
    for tbl in skill.findall("table"):
        name = tbl.get("name") or ""
        vals = (tbl.text or "").split()
        out[name] = vals
        if name.startswith("#"):
            out[name[1:]] = vals
        else:
            out["#" + name] = vals
    return out


def resolve_values(raw: str | None, tables: dict[str, list[str]], levels: int) -> list[float] | None:
    if raw is None:
        return None
    raw = raw.strip()
    if not raw:
        return None
    if raw.startswith("#"):
        tbl = tables.get(raw) or tables.get(raw[1:])
        if not tbl:
            return None
        nums: list[float] = []
        for x in tbl:
            try:
                nums.append(float(x))
            except ValueError:
                return None
        if not nums:
            return None
        if len(nums) < levels:
            nums = nums + [nums[-1]] * (levels - len(nums))
        return nums[:levels]
    try:
        v = float(raw)
    except ValueError:
        return None
    return [v] * levels


def is_enchant_ref(raw: str | None) -> bool:
    return bool(raw) and "ench" in raw.lower()


@dataclass
class ParsedConditions:
    using: list[str] | None = None
    not_using: list[str] | None = None
    using_slot: list[str] | None = None
    resting: bool | None = None
    moving: bool | None = None
    running: bool | None = None
    standing: bool | None = None
    night: bool | None = None
    hp_below: int | None = None
    position: str | None = None  # front | side | behind


def _parse_using(node: ET.Element, inverted: bool) -> list[str]:
    kinds = node.get("kind") or ""
    return [k.strip().upper() for k in re.split(r"[\s,]+", kinds) if k.strip()]


def parse_func_conditions(skill_id: int, node: ET.Element) -> ParsedConditions:
    """Parse aCis / Mobius condition children on a stat func. Fail loud on unsupported tags."""
    out = ParsedConditions()
    not_using: list[str] = []
    using_slot: list[str] = []

    def walk(el: ET.Element, inverted: bool = False) -> None:
        tag = el.tag.split("}")[-1]
        if tag.lower() in FUNC_TAGS:
            return
        if tag == "using":
            kinds = _parse_using(el, inverted)
            slot = (el.get("slot") or "").strip().lower()
            if inverted:
                not_using.extend(kinds)
            else:
                if out.using is None:
                    out.using = []
                out.using.extend(kinds)
                if slot:
                    using_slot.append(slot)
        elif tag == "player":
            hp = el.get("hp")
            if hp is not None:
                out.hp_below = int(float(hp))
            if el.get("resting") is not None:
                out.resting = el.get("resting", "").strip().lower() == "true"
            if el.get("moving") is not None:
                out.moving = el.get("moving", "").strip().lower() == "true"
            if el.get("running") is not None:
                out.running = el.get("running", "").strip().lower() == "true"
            if el.get("standing") is not None:
                out.standing = el.get("standing", "").strip().lower() == "true"
            front = el.get("front")
            behind = el.get("behind")
            if front is not None:
                if front.lower() == "true":
                    out.position = "front"
                elif behind is None and front.lower() == "false":
                    pass
            if behind is not None:
                if behind.lower() == "true":
                    out.position = "behind"
        elif tag == "game":
            if el.get("night") is not None:
                out.night = el.get("night", "").strip().lower() == "true"
            elif el.get("time") is not None:
                t = (el.get("time") or "").strip().lower()
                if t == "night":
                    out.night = True
                elif t == "day":
                    out.night = False
                else:
                    raise SkillStatFuncError(skill_id, f"unsupported game.time={el.get('time')!r}")
            else:
                raise SkillStatFuncError(skill_id, f"unsupported game condition attrs={list(el.attrib)!r}")
        elif tag == "and":
            front_false = behind_false = False
            for ch in list(el):
                ctag = ch.tag.split("}")[-1]
                if ctag == "player" and ch.get("front", "").lower() == "false":
                    front_false = True
                if ctag == "player" and ch.get("behind", "").lower() == "false":
                    behind_false = True
            if front_false and behind_false:
                out.position = "side"
            else:
                for ch in list(el):
                    walk(ch, inverted)
        elif tag == "not":
            for ch in list(el):
                walk(ch, inverted=not inverted)
        elif tag in ("or", "target", "zone", "game", "skill", "item", "category"):
            raise SkillStatFuncError(skill_id, f"unsupported condition tag <{tag}>")
        elif tag in ("value", "param"):
            return
        elif tag == "player" and len(el.attrib) == 0:
            return
        else:
            raise SkillStatFuncError(skill_id, f"unsupported condition tag <{tag}>")

    for ch in list(node):
        walk(ch)

    if not_using:
        out.not_using = not_using
    if using_slot:
        out.using_slot = using_slot
    return out


def effect_row(
    skill_id: int,
    fn: ET.Element,
    tables: dict[str, list[str]],
    levels: int,
    *,
    allow_pvp_damage_stats: bool = False,
) -> dict:
    tag = _func_tag(fn)
    if tag not in SUPPORTED_XML_OPS:
        raise SkillStatFuncError(skill_id, f"unsupported op <{fn.tag}>")
    raw_stat = fn.get("stat") or ""
    stat = canonical_stat(raw_stat)
    allowed_pvp = allow_pvp_damage_stats and stat in PVP_DAMAGE_STAT_NAMES
    if (
        stat not in CANONICAL_STAT_NAMES
        and stat not in BASE_STAT_NAMES
        and raw_stat not in NPC_RACE_STAT_NAMES
        and not allowed_pvp
    ):
        raise SkillStatFuncError(skill_id, f"unsupported stat {raw_stat!r} (canonical {stat!r})")
    if raw_stat in NPC_RACE_STAT_NAMES:
        stat = raw_stat
    raw = fn.get("val")
    if is_enchant_ref(raw):
        raise SkillStatFuncError(skill_id, f"enchant table {raw!r} on stat {stat}")
    values = resolve_values(raw, tables, levels)
    if values is None:
        raise SkillStatFuncError(skill_id, f"cannot resolve val {raw!r} for stat {stat}")
    cond = parse_func_conditions(skill_id, fn)
    row: dict = {
        "stat": stat,
        "op": XML_OP_TO_JSON[tag],
        "values": values,
        "order": parse_order(fn.get("order"), skill_id=skill_id, context=f"<{fn.tag}>"),
    }
    if cond.using:
        row["using"] = cond.using
    if cond.not_using:
        row["notUsing"] = cond.not_using
    if cond.using_slot:
        row["usingSlot"] = cond.using_slot
    if cond.resting:
        row["resting"] = True
    if cond.moving:
        row["moving"] = True
    if cond.running:
        row["running"] = True
    if cond.standing:
        row["standing"] = True
    if cond.night is not None:
        row["night"] = cond.night
    if cond.hp_below is not None:
        row["hpBelow"] = cond.hp_below
    if cond.position:
        row["position"] = cond.position
    # aCis Focus Chance (356): positional <rCrit basemul> deltas fold on Mobius critRatePos multipliers.
    if row.get("stat") == "critRate" and row.get("position") and row.get("op") == "basemul":
        row["stat"] = "critRatePos"
        row["op"] = "mul"
        row["values"] = [1.0 + v for v in row["values"]]
    return row


A2_HEAL_AND_RACE_STATS: frozenset[str] = frozenset({"healEffect"}) | NPC_RACE_STAT_NAMES


def collect_stat_funcs(skill: ET.Element) -> list[dict]:
    """Walk <for> and nested <effect> nodes in document order; skip trait-only effects."""
    skill_id = int(skill.get("id"))
    levels = int(skill.get("levels") or 1)
    tables = skill_tables(skill)
    fr = skill.find("for")
    if fr is None:
        return []
    out: list[dict] = []
    for parent in [fr, *list(fr.findall("effect"))]:
        ename = parent.get("name") if parent is not fr else None
        if ename in ("DefenceTrait", "AttackTrait"):
            continue
        for fn in parent:
            if _func_tag(fn) not in FUNC_TAGS:
                continue
            out.append(effect_row(skill_id, fn, tables, levels))
    return out


def collect_stat_funcs_for_stats(skill: ET.Element, stats: frozenset[str]) -> list[dict]:
    """Emit only rows whose stat is in *stats*; does not treat other funcs as errors."""
    skill_id = int(skill.get("id"))
    levels = int(skill.get("levels") or 1)
    tables = skill_tables(skill)
    fr = skill.find("for")
    if fr is None:
        return []
    allow_pvp = stats <= PVP_DAMAGE_STAT_NAMES
    out: list[dict] = []
    for parent in [fr, *list(fr.findall("effect"))]:
        ename = parent.get("name") if parent is not fr else None
        if ename in ("DefenceTrait", "AttackTrait"):
            continue
        for fn in parent:
            if _func_tag(fn) not in FUNC_TAGS:
                continue
            raw_stat = fn.get("stat") or ""
            stat = canonical_stat(raw_stat)
            if raw_stat in NPC_RACE_STAT_NAMES:
                stat = raw_stat
            if stat not in stats:
                continue
            out.append(
                effect_row(skill_id, fn, tables, levels, allow_pvp_damage_stats=allow_pvp)
            )
    return out


def operate_type(skill: ET.Element) -> str:
    for c in skill:
        tag = c.tag.split("}")[-1]
        if tag == "set" and c.get("name") == "operateType":
            return (c.get("val") or "").strip()
    return ""


def is_passive_skill(skill: ET.Element) -> bool:
    op = operate_type(skill).upper()
    return op in ("P", "OP_PASSIVE")


def load_acis_skill_index(skills_dir: Path) -> dict[int, ET.Element]:
    idx: dict[int, ET.Element] = {}
    for fp in sorted(skills_dir.glob("*.xml")):
        root = ET.parse(fp).getroot()
        for sk in root:
            if sk.tag.split("}")[-1] != "skill":
                continue
            idx[int(sk.get("id"))] = sk
    return idx


def canonical_effect_key(effect: dict) -> str:
    """Stable comparison key (includes aCis <c>order</c> so passives resync when order was missing in JSON)."""
    return json.dumps(dict(effect), sort_keys=True)


def effects_equal(a: list[dict], b: list[dict]) -> bool:
    return [canonical_effect_key(x) for x in a] == [canonical_effect_key(x) for x in b]


def normalize_effects_for_write(effects: list[dict]) -> list[dict]:
    return [dict(e) for e in effects]


def split_combat_and_base_stat_effects(effects: list[dict]) -> tuple[list[dict], list[dict]]:
    combat: list[dict] = []
    base: list[dict] = []
    for row in effects:
        if row.get("stat") in BASE_STAT_NAMES:
            base.append(row)
        else:
            combat.append(row)
    return combat, base
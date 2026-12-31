"""aCis Interlude C6 skill XML → Fineage castCondition / usingKinds (separate from Mobius parser).

Reads pinned ``ref/acis-382-stable/data/xml/skills/``: ``weaponsAllowed`` → usingKinds;
each ``<cond>`` block → JSON (multiple conds AND-combined). ``<using kind>`` inside cond is allowed.
"""
from __future__ import annotations

import xml.etree.ElementTree as ET
from pathlib import Path

from mobius_condition_parse import (
    game_node,
    parse_bool,
    parse_int,
    player_node,
    tag,
    target_node,
    using_node,
)

ACIS_WEAPON_KINDS = frozenset(
    {
        "SWORD",
        "BLUNT",
        "DAGGER",
        "BOW",
        "POLE",
        "DUAL",
        "DUALFIST",
        "FIST",
        "FISHINGROD",
        "ETC",
        "BIGSWORD",
        "BIGBLUNT",
        "DUALDAGGER",
        "ANCIENTSWORD",
        "CROSSBOW",
        "RAPIER",
        "SHIELD",
    }
)

# Deferred to PR B (#1622): do not import or overwrite castCondition when present in aCis XML.
PR_B_PLAYER_ATTRS = frozenset(
    {
        "olympiad",
        "seed_fire",
        "seed_water",
        "seed_wind",
        "seed_any",
        "seed_various",
        "spell_force",
        "battle_force",
        "riding",
    }
)


def table_values(skill: ET.Element, ref: str) -> list[str] | None:
    ref = (ref or "").strip()
    if not ref.startswith("#"):
        return None
    for tbl in skill.findall("table"):
        if tbl.get("name") == ref:
            return [p for p in (tbl.text or "").split() if p.strip()]
    return None


def weapons_allowed(skill: ET.Element) -> list[str]:
    for node in skill:
        if tag(node) == "set" and node.get("name") == "weaponsAllowed":
            raw = node.get("val") or ""
            kinds = [k.strip().upper() for k in raw.split(",") if k.strip()]
            unknown = [k for k in kinds if k not in ACIS_WEAPON_KINDS]
            if unknown:
                sid = skill.get("id", "?")
                raise ValueError(f"aCis skill {sid}: unknown weaponsAllowed kind(s) {unknown}")
            return kinds
    return []


def _parse_condition_el(el: ET.Element | None, skill: ET.Element) -> dict | None:
    if el is None:
        return None
    t = tag(el)
    if t == "and":
        kids = [
            _parse_condition_el(ch, skill)
            for ch in el
            if tag(ch) in ("and", "or", "not", "player", "target", "using", "game")
        ]
        kids = [k for k in kids if k]
        if not kids:
            return None
        if len(kids) == 1:
            return kids[0]
        return {"op": "and", "items": kids}
    if t == "or":
        kids = [
            _parse_condition_el(ch, skill)
            for ch in el
            if tag(ch) in ("and", "or", "not", "player", "target", "using", "game")
        ]
        kids = [k for k in kids if k]
        if not kids:
            return None
        return {"op": "or", "items": kids}
    if t == "not":
        for ch in el:
            if tag(ch) in ("and", "or", "not", "player", "target", "using", "game"):
                inner = _parse_condition_el(ch, skill)
                if inner:
                    return {"op": "not", "item": inner}
        return None
    if t == "player":
        return player_node(el, skill)
    if t == "target":
        return target_node(el)
    if t == "using":
        return using_node(el)
    if t == "game":
        return game_node(el)
    raise ValueError(f"aCis skill {skill.get('id')}: unknown condition node <{t}>")


def iter_cond_elements(skill: ET.Element):
    for ch in skill:
        if tag(ch) == "cond":
            yield ch


def has_pr_b_cond_attrs(skill: ET.Element) -> bool:
    """True when aCis XML uses PR B condition attributes (import deferred)."""
    for cond_el in iter_cond_elements(skill):
        for el in cond_el.iter():
            t = tag(el)
            if t == "player":
                for key in el.attrib:
                    if key.lower() in PR_B_PLAYER_ATTRS:
                        return True
            if t == "target":
                return True
    return False


def is_deferred_item_cond(skill: ET.Element) -> bool:
    """True when every ``<cond>`` block is only inv/weight or flying (PR B item/potion scope)."""
    saw = False
    for cond_el in iter_cond_elements(skill):
        saw = True
        player_attrs: set[str] = set()
        has_using = False
        for el in cond_el.iter():
            t = tag(el)
            if t == "player":
                player_attrs.update(k.lower() for k in el.attrib)
            if t == "using":
                has_using = True
        if has_using:
            return False
        if player_attrs and player_attrs not in ({"invsize", "weight"}, {"flying"}):
            if player_attrs <= {"invsize", "weight"} or player_attrs == {"flying"}:
                continue
            return False
        if not player_attrs:
            return False
    return saw


def should_regen_cast_condition(skill: ET.Element) -> bool:
    """Whether PR A may set/clear castCondition for this skill id."""
    sid = int(skill.get("id"))
    conds = list(iter_cond_elements(skill))
    if not conds:
        return sid < 2000
    if has_pr_b_cond_attrs(skill):
        return False
    if sid >= 2000 and is_deferred_item_cond(skill):
        return False
    return True


def cast_condition_from_skill(skill: ET.Element) -> dict | None:
    """Parse all ``<cond>`` blocks; multiple roots are AND-combined."""
    parts: list[dict] = []
    for cond_el in iter_cond_elements(skill):
        roots = [
            ch
            for ch in cond_el
            if tag(ch) in ("and", "or", "not", "player", "target", "using", "game")
        ]
        if len(roots) != 1:
            raise ValueError(
                f"aCis skill {skill.get('id')}: expected one root in <cond>, got {len(roots)}"
            )
        tree = _parse_condition_el(roots[0], skill)
        if tree:
            parts.append(tree)
    if not parts:
        return None
    if len(parts) == 1:
        return parts[0]
    return {"op": "and", "items": parts}


def is_charge_family_skill(skill: ET.Element) -> bool:
    """Skills that build, gate on, or consume force/sonic charges (aCis catalog rule)."""
    for node in skill:
        if tag(node) == "set" and node.get("name") in ("numCharges", "maxCharges"):
            return True
    for el in skill.iter():
        if tag(el) == "player" and el.get("Charges"):
            return True
    return False


def charge_family_ids(skills_dir: Path) -> list[int]:
    found: set[int] = set()
    for path in sorted(skills_dir.glob("*.xml")):
        root = ET.parse(path).getroot()
        for skill in root.findall("skill"):
            if is_charge_family_skill(skill):
                found.add(int(skill.get("id")))
    return sorted(found)


def load_skill_bodies(skills_dir: Path) -> dict[int, ET.Element]:
    bodies: dict[int, ET.Element] = {}
    for path in sorted(skills_dir.glob("*.xml")):
        root = ET.parse(path).getroot()
        for node in root.findall("skill"):
            bodies[int(node.get("id"))] = node
    return bodies
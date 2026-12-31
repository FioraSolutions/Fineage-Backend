"""aCis Interlude C6 skill XML → Fineage castCondition / usingKinds (separate from Mobius parser).

Reads pinned ``ref/acis-382-stable/data/xml/skills/``: ``weaponsAllowed`` → usingKinds only;
``<cond msgId="113">`` inner tree → castCondition only (never embed weapon kinds in castCondition).
"""
from __future__ import annotations

import xml.etree.ElementTree as ET
from pathlib import Path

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


def tag(el: ET.Element) -> str:
    return el.tag.split("}")[-1]


def parse_int(raw: str | None) -> int | None:
    if raw is None or not str(raw).strip():
        return None
    try:
        return int(str(raw).strip(), 0)
    except ValueError:
        return None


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


def _collect_using_nodes(node: dict | None) -> list[dict]:
    if not node:
        return []
    if node.get("op") == "using":
        return [node]
    if node.get("op") in ("and", "or"):
        out: list[dict] = []
        for item in node.get("items") or []:
            out.extend(_collect_using_nodes(item))
        return out
    if node.get("op") == "not":
        return _collect_using_nodes(node.get("item"))
    return []


def _player_node(el: ET.Element, skill: ET.Element) -> dict | None:
    attrs = {k.lower(): v for k, v in el.attrib.items()}
    if not attrs:
        return None
    out: dict = {"op": "player"}
    for key, val in attrs.items():
        if key == "charges":
            resolved = table_values(skill, val)
            if resolved:
                ints = [parse_int(x) for x in resolved]
                ints = [x for x in ints if x is not None]
                if not ints:
                    raise ValueError(f"aCis skill {skill.get('id')}: empty Charges table {val!r}")
                if len(ints) == 1:
                    out["charges"] = ints[0]
                else:
                    out["chargesByLevel"] = ints
            else:
                n = parse_int(val)
                if n is None:
                    raise ValueError(f"aCis skill {skill.get('id')}: invalid Charges={val!r}")
                out["charges"] = n
        else:
            raise ValueError(
                f"aCis skill {skill.get('id')}: unsupported player condition attribute {key!r}"
            )
    return out if len(out) > 1 else None


def _parse_condition_el(el: ET.Element | None, skill: ET.Element) -> dict | None:
    if el is None:
        return None
    t = tag(el)
    if t == "and":
        kids = [
            _parse_condition_el(ch, skill)
            for ch in el
            if tag(ch) in ("and", "or", "not", "player", "using")
        ]
        kids = [k for k in kids if k]
        if not kids:
            return None
        if len(kids) == 1:
            return kids[0]
        return {"op": "and", "items": kids}
    if t == "or":
        kids = [_parse_condition_el(ch, skill) for ch in el if tag(ch) in ("and", "or", "not", "player", "using")]
        kids = [k for k in kids if k]
        if not kids:
            return None
        return {"op": "or", "items": kids}
    if t == "not":
        for ch in el:
            if tag(ch) in ("and", "or", "not", "player", "using"):
                inner = _parse_condition_el(ch, skill)
                if inner:
                    return {"op": "not", "item": inner}
        return None
    if t == "player":
        return _player_node(el, skill)
    if t == "using":
        kind = el.get("kind") or ""
        kinds = [k.strip().upper() for k in kind.split(",") if k.strip()]
        unknown = [k for k in kinds if k not in ACIS_WEAPON_KINDS]
        if unknown:
            raise ValueError(f"aCis skill {skill.get('id')}: unknown <using kind> {unknown}")
        return {"op": "using", "kinds": kinds}
    raise ValueError(f"aCis skill {skill.get('id')}: unknown condition node <{t}>")


def cast_condition_from_skill(skill: ET.Element) -> dict | None:
    """Parse the first ``<cond>`` block into a JSON tree. Raises if weapon kinds appear inside cond."""
    cond_el = None
    for ch in skill:
        if tag(ch) == "cond":
            cond_el = ch
            break
    if cond_el is None:
        return None
    roots = [
        ch
        for ch in cond_el
        if tag(ch) in ("and", "or", "not", "player", "using")
    ]
    if len(roots) != 1:
        raise ValueError(f"aCis skill {skill.get('id')}: expected one root in <cond>, got {len(roots)}")
    tree = _parse_condition_el(roots[0], skill)
    for using in _collect_using_nodes(tree):
        raise ValueError(
            f"aCis skill {skill.get('id')}: <cond> must not contain <using kind> "
            f"(use weaponsAllowed → usingKinds): {using}"
        )
    return tree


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
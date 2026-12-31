"""Mobius CT_0 skill <conditions> tree → JSON (shared by gen_skill_cast_conditions / gen_skill_conditions)."""
from __future__ import annotations

import xml.etree.ElementTree as ET


def tag(el: ET.Element) -> str:
    return el.tag.split("}")[-1]


def parse_bool(raw: str | None) -> bool:
    return (raw or "").strip().lower() in ("true", "1", "yes")


def parse_int(raw: str | None) -> int | None:
    if raw is None or not str(raw).strip():
        return None
    try:
        return int(str(raw).strip(), 0)
    except ValueError:
        return None


def parse_inside_zone_ids(raw: str | None) -> int | list[int] | None:
    """Mobius <player insideZoneId="10501,10502,..."/> — one id or a comma-separated OR list."""
    if raw is None or not str(raw).strip():
        return None
    text = str(raw).strip()
    parts = [p.strip() for p in text.replace(";", ",").split(",") if p.strip()]
    if not parts:
        return None
    if len(parts) == 1:
        return parse_int(parts[0])
    ids: list[int] = []
    for part in parts:
        n = parse_int(part)
        if n is None:
            raise ValueError(f"insideZoneId list contains non-integer {part!r} in {text!r}")
        ids.append(n)
    return ids


def table_values(skill: ET.Element, ref: str) -> list[str] | None:
    ref = (ref or "").strip()
    if not ref.startswith("#"):
        return None
    for tbl in skill.findall("table"):
        if tbl.get("name") == ref:
            return [p for p in (tbl.text or "").split() if p.strip()]
    return None


def player_node(el: ET.Element, skill: ET.Element | None = None) -> dict | None:
    attrs = {k.lower(): v for k, v in el.attrib.items()}
    if not attrs:
        return None
    out: dict = {"op": "player"}
    seed_req: list[int] | None = None
    for key, val in attrs.items():
        if key in (
            "cansummon",
            "cansummonsiegegolem",
            "cancreatebase",
            "canescape",
            "canresurrect",
            "cansweep",
            "cantakecastle",
            "callpc",
            "siegezone",
            "isridingstrider",
            "flying",
            "chaotic",
            "resting",
            "moving",
            "running",
            "standing",
            "behind",
            "front",
        ):
            out[key] = parse_bool(val)
        elif key == "charges":
            resolved = table_values(skill, val) if skill is not None else None
            if resolved:
                ints = [parse_int(x) for x in resolved]
                ints = [x for x in ints if x is not None]
                if len(ints) == 1:
                    out["charges"] = ints[0]
                elif ints:
                    out["chargesByLevel"] = ints
            else:
                n = parse_int(val)
                if n is not None:
                    out["charges"] = n
        elif key in ("invsize", "weight", "hp", "mp", "level", "sex", "clanhall"):
            n = parse_int(val)
            if n is not None:
                out[key] = n
        elif key == "levelrange":
            parts = [p.strip() for p in val.split(";") if p.strip()]
            if len(parts) == 2:
                lo, hi = parse_int(parts[0]), parse_int(parts[1])
                if lo is not None and hi is not None:
                    out["levelRange"] = [lo, hi]
        elif key == "insidezoneid":
            parsed = parse_inside_zone_ids(val)
            if isinstance(parsed, int):
                out["insideZoneId"] = parsed
            elif isinstance(parsed, list):
                out["insideZoneIds"] = parsed
            elif val and str(val).strip():
                raise ValueError(f"insideZoneId could not be parsed: {val!r}")
        elif key == "races":
            out["races"] = [r.strip().upper() for r in val.split(",") if r.strip()]
        elif key == "elementseeds":
            n = parse_int(val)
            if n is not None:
                out["elementSeeds"] = n
        elif key == "elementseed":
            parts = [p.strip() for p in val.split(",") if p.strip()]
            if parts:
                out["elementSeed"] = parts[0].upper()
                if len(parts) > 1:
                    n = parse_int(parts[1])
                    if n is not None:
                        out["elementSeedCount"] = n
        elif key == "active_effect_id_lvl":
            parts = [p.strip() for p in val.split(",") if p.strip()]
            if parts:
                sid = parse_int(parts[0])
                if sid is not None:
                    out["activeEffectId"] = sid
                    if len(parts) > 1:
                        lv = parse_int(parts[1])
                        if lv is not None:
                            out["activeEffectLevel"] = lv
        elif key == "active_skill_id_lvl":
            parts = [p.strip() for p in val.split(",") if p.strip()]
            sid = parse_int(parts[0] if parts else None)
            if sid is not None:
                out["activeSkillId"] = sid
                if len(parts) > 1:
                    lv = parse_int(parts[1])
                    if lv is not None:
                        out["activeSkillLevel"] = lv
        elif key in ("seed_fire", "seed_water", "seed_wind", "seed_various", "seed_any"):
            if seed_req is None:
                seed_req = [0, 0, 0, 0, 0]
            idx = {
                "seed_fire": 0,
                "seed_water": 1,
                "seed_wind": 2,
                "seed_various": 3,
                "seed_any": 4,
            }[key]
            seed_req[idx] = parse_int(val) or 0
        elif key == "spell_force":
            n = parse_int(val)
            if n is not None:
                out["spellForce"] = n
        elif key == "battle_force":
            n = parse_int(val)
            if n is not None:
                out["battleForce"] = n
        elif key == "olympiad":
            out["olympiad"] = parse_bool(val)
        elif key == "riding":
            out["riding"] = parse_bool(val)
        else:
            out[key] = val
    if seed_req is not None and any(seed_req):
        out["elementSeedRequire"] = seed_req
    return out if len(out) > 1 else None


def target_node(el: ET.Element) -> dict | None:
    attrs = {k.lower(): v for k, v in el.attrib.items()}
    if not attrs:
        return None
    out: dict = {"op": "target"}
    for key, val in attrs.items():
        if key == "race":
            out["race"] = val.strip().upper()
        elif key == "npcid":
            out["npcIds"] = [int(x.strip()) for x in val.split(";") if x.strip().isdigit()]
        elif key == "npctype":
            out["npcType"] = val.strip()
        elif key == "mypartyexceptme":
            out["myPartyExceptMe"] = parse_bool(val)
        elif key == "active_skill_id":
            n = parse_int(val)
            if n is not None:
                out["activeSkillId"] = n
        elif key == "race_id":
            out["raceIds"] = [int(x.strip(), 0) for x in val.split(",") if x.strip()]
        elif key == "hp_min_max":
            parts = [p.strip() for p in val.split(",") if p.strip()]
            if len(parts) == 2:
                lo, hi = parse_int(parts[0]), parse_int(parts[1])
                if lo is not None and hi is not None:
                    out["hpMinMax"] = [lo, hi]
        else:
            out[key] = val
    return out if len(out) > 1 else None


def using_node(el: ET.Element) -> dict | None:
    kind = el.get("kind")
    slot = el.get("slot")
    if kind:
        kinds = [k.strip().upper() for k in kind.split(",") if k.strip()]
        return {"op": "using", "kinds": kinds}
    if slot:
        slots = [s.strip().lower() for s in slot.split(",") if s.strip()]
        return {"op": "using", "slots": slots}
    return None


def game_node(el: ET.Element) -> dict | None:
    attrs = {k.lower(): v for k, v in el.attrib.items()}
    if not attrs:
        return None
    out: dict = {"op": "game"}
    for key, val in attrs.items():
        if key == "time":
            out["time"] = val.strip().lower()
        elif key == "chance":
            n = parse_int(val)
            if n is not None:
                out["chance"] = n
        else:
            out[key] = val
    return out if len(out) > 1 else None


def parse_condition(el: ET.Element | None, skill: ET.Element | None = None) -> dict | None:
    if el is None:
        return None
    t = tag(el)
    if t == "and":
        kids = [
            parse_condition(ch, skill)
            for ch in el
            if tag(ch) in ("and", "or", "not", "player", "target", "using", "game")
        ]
        kids = [k for k in kids if k]
        return {"op": "and", "items": kids} if kids else None
    if t == "or":
        kids = [
            parse_condition(ch, skill)
            for ch in el
            if tag(ch) in ("and", "or", "not", "player", "target", "using", "game")
        ]
        kids = [k for k in kids if k]
        return {"op": "or", "items": kids} if kids else None
    if t == "not":
        for ch in el:
            if tag(ch) in ("and", "or", "not", "player", "target", "using", "game"):
                inner = parse_condition(ch, skill)
                return {"op": "not", "item": inner} if inner else None
        return None
    if t == "player":
        return player_node(el, skill)
    if t == "target":
        return target_node(el)
    if t == "using":
        return using_node(el)
    if t == "game":
        return game_node(el)
    return None


def conditions_tree_from_skill(skill: ET.Element) -> dict | None:
    cond_el = None
    for child in skill:
        if tag(child) == "conditions":
            cond_el = child
            break
    if cond_el is None:
        return None
    roots = [
        ch
        for ch in cond_el
        if tag(ch) in ("and", "or", "not", "player", "target", "using", "game")
    ]
    if len(roots) == 1:
        return parse_condition(roots[0], skill)
    parts = [parse_condition(ch, skill) for ch in roots]
    parts = [p for p in parts if p]
    return {"op": "and", "items": parts} if parts else None
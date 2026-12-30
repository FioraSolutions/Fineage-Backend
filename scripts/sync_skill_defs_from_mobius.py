#!/usr/bin/env python3
"""Sync Fineage skill definition and combat catalogs from Mobius CT_0 Interlude XML.

Transcribes values only (not GPL source). Updates existing rows; does not invent new
skill-combat entries (those need a damage/effect path first).

Usage:
  sync_skill_defs_from_mobius.py --family-root 0
  sync_skill_defs_from_mobius.py --class-ids 0,1,2
  sync_skill_defs_from_mobius.py --all
  sync_skill_defs_from_mobius.py --snapshot-only --family-root 0
"""
from __future__ import annotations

import argparse
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_SKILLS = Path("/workspace/mobius/L2J_Mobius_CT_0_Interlude/dist/game/data/stats/skills")
SKILLS_JSON = ROOT / "data/skills.json"
COMBAT_JSON = ROOT / "data/skill-combat.json"
CLASSES = ROOT / "data/classes.json"
TREES = ROOT / "data/skill-trees.json"
COMBAT_SNAP = ROOT / "tests/Fineage.Game.Tests/Fixtures/skill-combat-snapshot.json"
DEF_SNAP = ROOT / "tests/Fineage.Game.Tests/Fixtures/skill-definition-snapshot.json"
RETAIL_OVERRIDES = ROOT / "tests/Fineage.Game.Tests/Fixtures/skill-retail-overrides.json"


def descendants(classes: dict[int, dict], root: int) -> list[int]:
    out = {root}
    changed = True
    while changed:
        changed = False
        for cid, row in classes.items():
            if cid not in out and row.get("parentClassId") in out:
                out.add(cid)
                changed = True
    return sorted(out)


def family_skill_ids(class_ids: set[int]) -> set[int]:
    ids: set[int] = set()
    for tree in json.loads(TREES.read_text())["trees"]:
        if tree["classId"] in class_ids:
            for row in tree["skills"]:
                ids.add(row["skillId"])
    return ids


def none_as_empty(text: str) -> str:
    text = (text or "").strip()
    return "" if text.upper() == "NONE" else text


def clamp_non_negative(vals):
    if not vals:
        return vals
    return [0 if isinstance(v, (int, float)) and v < 0 else v for v in vals]


def parse_num(text: str):
    try:
        v = float(text)
    except (TypeError, ValueError):
        return None
    if v == int(v):
        return int(v)
    return v


def skill_tables(node: ET.Element) -> dict[str, list[str]]:
    tables: dict[str, list[str]] = {}
    for tbl in node.findall("table"):
        name = tbl.get("name") or ""
        vals = (tbl.text or "").split()
        tables[name] = vals
        if name.startswith("#"):
            tables[name[1:]] = vals
        else:
            tables["#" + name] = vals
    return tables


def direct(node: ET.Element, tag: str) -> ET.Element | None:
    for child in list(node):
        if child.tag.split("}")[-1] == tag:
            return child
    return None


def leveled_child_values(el: ET.Element, levels: int):
    """Mobius CT_0 xsd: <tag><value level=\"n\">…</value></tag>."""
    by_level: dict[int, float] = {}
    for child in list(el):
        if child.tag.split("}")[-1] != "value":
            continue
        lvl = parse_num(child.get("level") or "")
        if lvl is None:
            continue
        n = parse_num((child.text or "").strip())
        if n is not None:
            by_level[int(lvl)] = n
    if not by_level:
        return None
    out: list[float] = []
    for i in range(1, levels + 1):
        if i not in by_level:
            raise ValueError(f"Mobius <value level=\"{i}\"> missing under <{el.tag.split('}')[-1]}>")
        out.append(by_level[i])
    return out


def skill_level_count(node: ET.Element) -> int:
    raw = node.get("toLevel") or node.get("levels") or "1"
    n = parse_num(raw)
    return max(1, int(n)) if n is not None else 1


def unresolved_table_ref(
    node: ET.Element, tag: str, tables: dict[str, list[str]], levels: int, fallback_table: str | None = None
) -> str | None:
    """When the element names a #table that does not resolve, return the ref text."""
    el = direct(node, tag)
    text = (el.text or "").strip() if el is not None else ""
    if text.startswith("#"):
        vals = tables.get(text) or tables.get(text.lstrip("#"))
        if not vals:
            return text
    if el is None and fallback_table:
        ref = fallback_table if fallback_table.startswith("#") else f"#{fallback_table}"
        vals = tables.get(ref) or tables.get(ref.lstrip("#"))
        if not vals:
            return ref
    return None


def resolve(node: ET.Element, tag: str, tables: dict[str, list[str]], levels: int, fallback_table: str | None = None):
    """Return a per-level numeric list, or None if Mobius does not publish the field."""
    if unresolved_table_ref(node, tag, tables, levels, fallback_table):
        return None
    el = direct(node, tag)
    if el is not None:
        leveled = leveled_child_values(el, levels)
        if leveled is not None:
            return leveled
    text = (el.text or "").strip() if el is not None else ""
    if text.startswith("#"):
        vals = tables.get(text) or tables.get(text.lstrip("#"))
        if not vals:
            return None
        return _fit(vals, levels)
    if text:
        n = parse_num(text)
        if n is None:
            return None
        return [n] * levels
    if fallback_table:
        vals = tables.get(fallback_table) or tables.get(fallback_table.lstrip("#"))
        if vals:
            return _fit(vals, levels)
    return None


def _fit(vals: list[str], levels: int):
    nums = [parse_num(v) for v in vals]
    if any(n is None for n in nums):
        return None
    if len(nums) >= levels:
        return nums[:levels]
    # do not invent extra ranks from a short table
    return nums + [nums[-1]] * (levels - len(nums)) if nums else None


def text_of(node: ET.Element, tag: str) -> str:
    el = direct(node, tag)
    return (el.text or "").strip() if el is not None else ""


def bool_of(node: ET.Element, tag: str) -> bool:
    return text_of(node, tag).lower() == "true"


def parse_player_conditions(node: ET.Element) -> list[dict]:
    """Mobius <conditions msgId="113"><player …/></conditions>."""
    out: list[dict] = []
    for el in node.iter():
        if el.tag.split("}")[-1] != "player":
            continue
        if el.get("elementSeeds"):
            out.append({"type": "elementSeeds", "value": int(el.get("elementSeeds"))})
        elif el.get("elementSeed"):
            raw = el.get("elementSeed", "")
            parts = [x.strip() for x in raw.split(",") if x.strip()]
            if not parts:
                continue
            rec = {"type": "elementSeed", "element": parts[0], "value": 1}
            if len(parts) > 1:
                rec["value"] = int(parts[1])
            out.append(rec)
        elif el.get("active_effect_id_lvl"):
            raw = el.get("active_effect_id_lvl", "")
            parts = [x.strip() for x in raw.split(",") if x.strip()]
            if not parts:
                continue
            rec = {"type": "activeEffectIdLvl", "skillId": int(parts[0]), "level": 1}
            if len(parts) > 1:
                rec["level"] = int(parts[1])
            out.append(rec)
    return out


def parse_using(node: ET.Element) -> list[str]:
    kinds: list[str] = []
    seen: set[str] = set()
    for cond in node.iter():
        if cond.tag.split("}")[-1] != "using" or not cond.get("kind"):
            continue
        for raw in cond.get("kind", "").split(","):
            kind = raw.strip().upper()
            if kind and kind not in seen:
                seen.add(kind)
                kinds.append(kind)
    return kinds


def parse_mobius_skills(src: Path) -> dict[int, dict]:
    skills: dict[int, dict] = {}
    for path in sorted(src.glob("*.xml")):
        root = ET.parse(path).getroot()
        for node in root.iter("skill"):
            sid = int(node.get("id"))
            levels = skill_level_count(node)
            tables = skill_tables(node)
            skills[sid] = {
                "skillId": sid,
                "name": node.get("name") or "",
                "levels": levels,
                "operateType": text_of(node, "operateType"),
                "targetType": text_of(node, "targetType"),
                "isMagic": parse_num(text_of(node, "isMagic")) or 0,
                "isDebuff": bool_of(node, "isDebuff"),
                "overHit": bool_of(node, "overHit"),
                "abnormalType": none_as_empty(text_of(node, "abnormalType")),
                "abnormalVisualEffect": none_as_empty(text_of(node, "abnormalVisualEffect")),
                "trait": text_of(node, "trait"),
                "basicProperty": text_of(node, "basicProperty"),
                "activateRate": resolve(node, "activateRate", tables, levels),
                "activateRateUnresolved": unresolved_table_ref(node, "activateRate", tables, levels),
                "lvlBonusRate": parse_num(text_of(node, "lvlBonusRate")),
                "castRange": resolve(node, "castRange", tables, levels),
                "effectRange": resolve(node, "effectRange", tables, levels),
                "hitTime": resolve(node, "hitTime", tables, levels, "#hitTime"),
                "coolTime": resolve(node, "coolTime", tables, levels, "#coolTime"),
                "reuseDelay": resolve(node, "reuseDelay", tables, levels, "#reuseDelay"),
                "mpConsume": resolve(node, "mpConsume", tables, levels, "#mpConsume"),
                "mpInitialConsume": resolve(node, "mpInitialConsume", tables, levels, "#mpInitialConsume"),
                "power": resolve(node, "power", tables, levels, "#power"),
                "magicLevel": clamp_non_negative(resolve(node, "magicLevel", tables, levels, "#magicLevel")),
                "abnormalLevel": resolve(node, "abnormalLevel", tables, levels, "#abnormalLevel"),
                "abnormalTime": resolve(node, "abnormalTime", tables, levels, "#abnormalTime"),
                "effectPoint": resolve(node, "effectPoint", tables, levels, "#effectPoints"),
                "itemConsumeId": resolve(node, "itemConsumeId", tables, levels),
                "itemConsumeCount": resolve(node, "itemConsumeCount", tables, levels),
                "usingKinds": parse_using(node),
                "playerConditions": parse_player_conditions(node),
                "baseCritRate": parse_num(text_of(node, "baseCritRate")) or 0,
                "affectRange": resolve(node, "affectRange", tables, levels),
                "channelingTickInterval": parse_num(text_of(node, "channelingTickInterval")),
                "mpPerChanneling": parse_num(text_of(node, "mpPerChanneling")),
                "channelingSkillId": parse_num(text_of(node, "channelingSkillId")),
                "hasCastRange": direct(node, "castRange") is not None or "#castRange" in tables or "castRange" in tables,
                "hasEffectRange": direct(node, "effectRange") is not None or "#effectRange" in tables or "effectRange" in tables,
                "hasAffectRange": direct(node, "affectRange") is not None or "#affectRange" in tables or "affectRange" in tables,
                "hasCoolTime": direct(node, "coolTime") is not None,
                "hasHitTime": direct(node, "hitTime") is not None,
            }
    return skills


def first_or_scalar(vals, default=0):
    if not vals:
        return default
    if len(set(vals)) == 1:
        return vals[0]
    return vals[0]


def as_int_list(vals) -> list[int]:
    return [int(v) if not isinstance(v, int) and float(v) == int(v) else int(v) for v in vals]


def as_float_list(vals) -> list[float]:
    return [float(v) for v in vals]


def zeros(n: int) -> list[int]:
    return [0] * n


def apply_combat(row: dict, ms: dict) -> list[str]:
    """Patch an existing skill-combat.json row. Preserve kind / blow / lethal fields."""
    changed = []
    levels = ms["levels"]
    if row.get("name") != ms["name"]:
        row["name"] = ms["name"]
        changed.append("name")
    if row.get("levels") != levels:
        # keep catalog length in sync only when Mobius has more/fewer ranks and we have tables
        row["levels"] = levels
        changed.append("levels")

    if ms["power"] is not None:
        want = as_float_list(ms["power"])
        if row.get("power") != want:
            row["power"] = want
            changed.append("power")
    if ms["mpConsume"] is not None:
        want = as_int_list(ms["mpConsume"])
        if row.get("mpConsume") != want:
            row["mpConsume"] = want
            changed.append("mpConsume")
    want_init = as_int_list(ms["mpInitialConsume"]) if ms["mpInitialConsume"] is not None else zeros(levels)
    if row.get("mpInitialConsume") != want_init:
        row["mpInitialConsume"] = want_init
        changed.append("mpInitialConsume")

    # hit/cool time live only in skills.json levelData (apply_cast_times); a combat row never stores them.
    for key in ("hitTimeMs", "coolTimeMs"):
        if key in row:
            row.pop(key)
            changed.append(key)
    if ms["reuseDelay"] is not None:
        reuse = int(first_or_scalar(ms["reuseDelay"]))
        if row.get("reuseDelayMs") != reuse:
            row["reuseDelayMs"] = reuse
            changed.append("reuseDelayMs")

    # Only overwrite castRange when Mobius publishes one. Leave Fineage -1 (AoE/self sentinel) alone
    # when the XML omits the field.
    if ms["hasCastRange"] and ms["castRange"] is not None:
        cr = int(first_or_scalar(ms["castRange"]))
        if row.get("castRange") != cr:
            row["castRange"] = cr
            changed.append("castRange")
    if ms["hasEffectRange"] and ms["effectRange"] is not None:
        er = int(first_or_scalar(ms["effectRange"]))
        if row.get("effectRange") != er:
            row["effectRange"] = er
            changed.append("effectRange")

    if bool(row.get("overHit")) != bool(ms["overHit"]):
        row["overHit"] = bool(ms["overHit"])
        changed.append("overHit")
    if bool(row.get("magic")) != (ms["isMagic"] == 1):
        row["magic"] = ms["isMagic"] == 1
        changed.append("magic")

    if row.get("usingKinds") or ms["usingKinds"]:
        if list(row.get("usingKinds") or []) != list(ms["usingKinds"]):
            if ms["usingKinds"]:
                row["usingKinds"] = list(ms["usingKinds"])
            else:
                row.pop("usingKinds", None)
            changed.append("usingKinds")

    if ms["magicLevel"] is not None:
        want = as_int_list(ms["magicLevel"])
        if row.get("magicLevel") != want:
            row["magicLevel"] = want
            changed.append("magicLevel")

    return changed


def mobius_per_level(ms: dict, field: str) -> list[int]:
    """Mobius hitTime / coolTime of every rank, exactly as Skill.java reads them (pinned e4b90cdf,
    java/org/l2jmobius/gameserver/model/skill/Skill.java:249 _hitTime = set.getInt("hitTime", 0) and
    :250 _coolTime = set.getInt("coolTime", 0)).

    The value is the skill's own <hitTime>/<coolTime> element: a scalar repeats for every rank, a "#table" is read per rank.
    No element means 0 (the getInt default), even if a same-named table exists (Mobius only reads a table that the element
    names). A table that does not resolve to every rank is an error, never a guess.
    """
    levels = ms["levels"]
    has = ms["hasHitTime"] if field == "hitTime" else ms["hasCoolTime"]
    if not has:
        return [0] * levels
    vals = ms[field]
    if vals is None or not isinstance(vals, list) or len(vals) < levels:
        raise SystemExit(f"skill {ms['skillId']}: {field} in Mobius XML does not resolve to {levels} per-level values ({vals!r})")
    return [int(v) for v in vals[:levels]]


def mobius_magic_type(ms: dict) -> int:
    """Mobius <isMagic> mapped to Fineage SkillCatalog MagicType (0/1/2)."""
    magic = int(ms["isMagic"] or 0)
    if magic > 2:
        magic = 2
    return magic


def apply_magic_type(row: dict, ms: dict) -> list[str]:
    magic = mobius_magic_type(ms)
    if (row.get("magicType") or 0) == magic:
        return []
    if magic:
        row["magicType"] = magic
    else:
        row.pop("magicType", None)
    return ["magicType"]


def apply_cast_times(row: dict, ms: dict) -> list[str]:
    """Write Mobius hitTime and coolTime into every levelData row as explicit hitTimeMs / coolTimeMs.

    skills.json levelData[] is the ONE source of a skill's cast timing (#1276): no top-level hitTimeMs, nothing in
    skill-combat.json / npc-ai-support.json / item-skills.json. SkillCatalog throws on a rank without either value.
    """
    levels = ms["levels"]
    level_data = row.get("levelData") or []
    if len(level_data) != levels:
        raise SystemExit(f"skill {ms['skillId']}: levelData has {len(level_data)} rows for {levels} levels")
    changed = []
    for key, field in (("hitTimeMs", "hitTime"), ("coolTimeMs", "coolTime")):
        for data, value in zip(level_data, mobius_per_level(ms, field)):
            if data.get(key) != value:
                data[key] = value
                if key not in changed:
                    changed.append(key)
    if "hitTimeMs" in row:
        row.pop("hitTimeMs")
        changed.append("hitTimeMs.top")
    return changed


def apply_definition(row: dict, ms: dict) -> list[str]:
    changed = []
    levels = ms["levels"]
    if row.get("name") != ms["name"]:
        row["name"] = ms["name"]
        changed.append("name")
    if row.get("levels") != levels:
        row["levels"] = levels
        changed.append("levels")
    if ms["operateType"] and row.get("operateType") != ms["operateType"]:
        row["operateType"] = ms["operateType"]
        changed.append("operateType")
    want_passive = (ms["operateType"] or "").upper() == "P"
    if bool(row.get("passive")) != want_passive:
        row["passive"] = want_passive
        changed.append("passive")
    if ms["targetType"] and row.get("targetType") != ms["targetType"]:
        row["targetType"] = ms["targetType"]
        changed.append("targetType")

    if ms["hasCastRange"] and ms["castRange"] is not None:
        cr = int(first_or_scalar(ms["castRange"]))
        if (row.get("castRange") or 0) != cr:
            row["castRange"] = cr
            changed.append("castRange")
    if ms["hasEffectRange"] and ms["effectRange"] is not None:
        er = int(first_or_scalar(ms["effectRange"]))
        if (row.get("effectRange") or 0) != er:
            row["effectRange"] = er
            changed.append("effectRange")
        if er == 0:
            row.pop("effectRange", None)

    changed.extend(apply_cast_times(row, ms))

    if ms["reuseDelay"] is not None:
        if len(set(ms["reuseDelay"])) == 1:
            reuse = int(ms["reuseDelay"][0])
            if (row.get("reuseDelayMs") or 0) != reuse:
                row["reuseDelayMs"] = reuse
                changed.append("reuseDelayMs")
            # clear stale per-level overrides when the table is flat
            for lv in row.get("levelData") or []:
                if "reuseDelayMs" in lv:
                    lv.pop("reuseDelayMs", None)
                    changed.append("reuseDelayMs.level")
        else:
            # keep template as first; store per-level on levelData
            if (row.get("reuseDelayMs") or 0) != int(ms["reuseDelay"][0]):
                row["reuseDelayMs"] = int(ms["reuseDelay"][0])
                changed.append("reuseDelayMs")

    changed.extend(apply_magic_type(row, ms))

    if bool(row.get("isDebuff")) != bool(ms["isDebuff"]):
        if ms["isDebuff"]:
            row["isDebuff"] = True
        else:
            row.pop("isDebuff", None)
        changed.append("isDebuff")

    if (row.get("abnormalType") or "") != (ms["abnormalType"] or ""):
        if ms["abnormalType"]:
            row["abnormalType"] = ms["abnormalType"]
        else:
            row.pop("abnormalType", None)
        changed.append("abnormalType")

    ave = ms["abnormalVisualEffect"]
    if ave and ave != "NONE":
        if (row.get("abnormalVisualEffect") or "") != ave:
            row["abnormalVisualEffect"] = ave
            changed.append("abnormalVisualEffect")
    elif row.get("abnormalVisualEffect"):
        # Mobius NONE/absent: leave Fineage STEALTH and friends alone only if Mobius omitted the field.
        if ave == "NONE":
            row.pop("abnormalVisualEffect", None)
            changed.append("abnormalVisualEffect")

    if (row.get("trait") or "") != (ms["trait"] or ""):
        if ms["trait"]:
            row["trait"] = ms["trait"]
        else:
            row.pop("trait", None)
        changed.append("trait")
    if (row.get("basicProperty") or "") != (ms["basicProperty"] or ""):
        if ms["basicProperty"]:
            row["basicProperty"] = ms["basicProperty"]
        else:
            row.pop("basicProperty", None)
        changed.append("basicProperty")
    if ms["activateRate"] is not None and row.get("activateRate") != ms["activateRate"]:
        row["activateRate"] = int(ms["activateRate"])
        changed.append("activateRate")
    if ms["lvlBonusRate"] is not None and (row.get("lvlBonusRate") or 1) != ms["lvlBonusRate"]:
        row["lvlBonusRate"] = int(ms["lvlBonusRate"])
        changed.append("lvlBonusRate")

    if ms["abnormalTime"] is not None and len(set(ms["abnormalTime"])) == 1:
        want = int(ms["abnormalTime"][0] or 0)
        if (row.get("abnormalTimeSeconds") or 0) != want:
            if want:
                row["abnormalTimeSeconds"] = want
            else:
                row.pop("abnormalTimeSeconds", None)
            changed.append("abnormalTimeSeconds")

    if list(row.get("usingKinds") or []) != list(ms["usingKinds"]):
        if ms["usingKinds"]:
            row["usingKinds"] = list(ms["usingKinds"])
        else:
            row.pop("usingKinds", None)
        changed.append("usingKinds")

    if ms["effectPoint"] is not None:
        want = as_int_list(ms["effectPoint"])
        if row.get("effectPoint") != want:
            row["effectPoint"] = want
            changed.append("effectPoint")

    # per-level tables
    ldata = row.get("levelData")
    if not isinstance(ldata, list) or len(ldata) < levels:
        # do not rebuild the whole array here; only patch existing ranks
        ldata = ldata or []
    for i in range(min(levels, len(ldata) if ldata else 0)):
        lv = ldata[i]
        if lv.get("level") != i + 1:
            continue
        for field, key in (
            ("mpConsume", "mpConsume"),
            ("power", "power"),
            ("magicLevel", "magicLevel"),
            ("mpInitialConsume", "mpInitialConsume"),
        ):
            table = ms[key]
            if table is None:
                continue
            want = table[i] if i < len(table) else table[-1]
            want = int(want)
            # Fineage skill power is non-negative; Mobius uses negative <power> on some
            # non-damage utilities (Charm). Do not transcribe those as catalog power.
            if field == "power" and want < 0:
                continue
            got = int(lv.get(field) or 0)
            if got != want:
                if want or field != "mpInitialConsume":
                    lv[field] = want
                else:
                    lv.pop(field, None)
                changed.append(f"level.{field}")
        if ms["reuseDelay"] is not None and len(set(ms["reuseDelay"])) > 1:
            want = int(ms["reuseDelay"][i] if i < len(ms["reuseDelay"]) else ms["reuseDelay"][-1])
            if lv.get("reuseDelayMs") != want:
                lv["reuseDelayMs"] = want
                changed.append("level.reuseDelayMs")
        if ms["itemConsumeId"] is not None:
            want = int(ms["itemConsumeId"][i] if i < len(ms["itemConsumeId"]) else ms["itemConsumeId"][-1])
            if int(lv.get("itemConsumeId") or 0) != want:
                if want:
                    lv["itemConsumeId"] = want
                    if ms["itemConsumeCount"] is not None:
                        lv["itemConsumeCount"] = int(ms["itemConsumeCount"][i] if i < len(ms["itemConsumeCount"]) else 1)
                else:
                    lv.pop("itemConsumeId", None)
                    lv.pop("itemConsumeCount", None)
                changed.append("level.itemConsume")

    if ms.get("hasAffectRange") and ms.get("affectRange") is not None:
        ar_vals = as_int_list(ms["affectRange"])
        if len(set(ar_vals)) == 1:
            ar = ar_vals[0]
            if row.get("affectRange") != ar:
                if ar:
                    row["affectRange"] = ar
                else:
                    row.pop("affectRange", None)
                changed.append("affectRange")
        elif row.get("affectRange") != ar_vals:
            row["affectRange"] = ar_vals
            changed.append("affectRange")
    if ms.get("channelingTickInterval") is not None:
        tick = int(ms["channelingTickInterval"])
        if (row.get("channelingTickInterval") or 0) != tick:
            if tick:
                row["channelingTickInterval"] = tick
            else:
                row.pop("channelingTickInterval", None)
            changed.append("channelingTickInterval")
    if ms.get("mpPerChanneling") is not None:
        mp = int(ms["mpPerChanneling"])
        if (row.get("mpPerChanneling") or 0) != mp:
            if mp:
                row["mpPerChanneling"] = mp
            else:
                row.pop("mpPerChanneling", None)
            changed.append("mpPerChanneling")
    if ms.get("channelingSkillId") is not None:
        cid = int(ms["channelingSkillId"])
        if (row.get("channelingSkillId") or 0) != cid:
            if cid:
                row["channelingSkillId"] = cid
            else:
                row.pop("channelingSkillId", None)
            changed.append("channelingSkillId")
    want_conds = ms.get("playerConditions") or []
    if want_conds and row.get("playerConditions") != want_conds:
        row["playerConditions"] = want_conds
        changed.append("playerConditions")

    return changed


def first_int(vals, default=0):
    if not vals:
        return default
    return int(vals[0] if len(set(vals)) > 1 else vals[0])


def combat_snapshot_row(row: dict, ms: dict) -> dict:
    """Mobius-derived expectations for an existing combat catalog row."""
    levels = ms["levels"]
    snap = {
        "skillId": row["skillId"],
        "levels": levels,
        "kind": row["kind"],
        "magic": ms["isMagic"] == 1,
        "power": as_float_list(ms["power"]) if ms["power"] is not None else [0.0] * levels,
        "mpConsume": as_int_list(ms["mpConsume"]) if ms["mpConsume"] is not None else [0] * levels,
        "mpInitialConsume": as_int_list(ms["mpInitialConsume"]) if ms["mpInitialConsume"] is not None else [0] * levels,
        "reuseDelayMs": int(first_or_scalar(ms["reuseDelay"])) if ms["reuseDelay"] is not None else row["reuseDelayMs"],
        "overHit": bool(ms["overHit"]),
        "usingKinds": list(ms["usingKinds"]),
        "magicLevel": as_int_list(ms["magicLevel"]) if ms["magicLevel"] is not None else [],
    }
    # Unpublished Mobius castRange must not force Fineage AoE sentinels (-1) to 0.
    if ms["hasCastRange"] and ms["castRange"] is not None:
        cr = int(first_or_scalar(ms["castRange"]))
        if cr >= 0:
            snap["castRange"] = cr
    if ms["hasEffectRange"] and ms["effectRange"] is not None:
        er = int(first_or_scalar(ms["effectRange"]))
        if er >= 0:
            snap["effectRange"] = er
    return snap


def definition_snapshot_row(ms: dict) -> dict:
    ave = ms["abnormalVisualEffect"]
    if ave == "NONE":
        ave = ""
    snap = {
        "skillId": ms["skillId"],
        "operateType": ms["operateType"] or "",
        "targetType": ms["targetType"] or "",
        "reuseDelayMs": None if ms["reuseDelay"] is None else (
            as_int_list(ms["reuseDelay"]) if len(set(ms["reuseDelay"])) > 1 else int(ms["reuseDelay"][0])
        ),
        "magicType": min(2, int(ms["isMagic"] or 0)),
        "isDebuff": bool(ms["isDebuff"]),
        "abnormalType": ms["abnormalType"] or "",
        "abnormalVisualEffect": ave,
        "trait": ms["trait"] or "",
        "basicProperty": ms["basicProperty"] or "",
        "activateRate": (
            int(first_or_scalar(ms["activateRate"]))
            if isinstance(ms.get("activateRate"), list)
            else (int(ms["activateRate"]) if ms["activateRate"] is not None else None)
        ),
        "lvlBonusRate": int(ms["lvlBonusRate"]) if ms["lvlBonusRate"] is not None else None,
        "abnormalTimeSeconds": int(ms["abnormalTime"][0]) if ms["abnormalTime"] is not None and len(set(ms["abnormalTime"])) == 1 else None,
        "usingKinds": list(ms["usingKinds"]),
        "effectPoint": as_int_list(ms["effectPoint"]) if ms["effectPoint"] is not None else [],
        "mpConsume": as_int_list(ms["mpConsume"]) if ms["mpConsume"] is not None else [],
        "magicLevel": as_int_list(ms["magicLevel"]) if ms["magicLevel"] is not None else [],
        "mpInitialConsume": as_int_list(ms["mpInitialConsume"]) if ms["mpInitialConsume"] is not None else [],
    }
    powers = as_int_list(ms["power"]) if ms["power"] is not None else []
    if powers and all(p >= 0 for p in powers):
        snap["power"] = powers
    if ms["hasCastRange"] and ms["castRange"] is not None:
        cr = int(first_or_scalar(ms["castRange"]))
        if cr >= 0:
            snap["castRange"] = cr
    if ms["hasEffectRange"] and ms["effectRange"] is not None:
        er = int(first_or_scalar(ms["effectRange"]))
        if er >= 0:
            snap["effectRange"] = er
    return snap



def apply_retail_overrides(skills_by: dict[int, dict], def_map: dict | None = None) -> int:
    """Documented retail-client locks that differ from Mobius XML (e.g. skillgrp hit times)."""
    if not RETAIL_OVERRIDES.exists():
        return 0
    data = json.loads(RETAIL_OVERRIDES.read_text())
    rows = data.get("skills") if isinstance(data, dict) else data
    applied = 0
    for row in rows or []:
        sid = int(row["skillId"])
        skill = skills_by.get(sid)
        if skill is None:
            continue
        for key, value in row.items():
            if key in {"skillId", "reason"}:
                continue
            skill[key] = value
            if def_map is not None and sid in def_map:
                def_map[sid][key] = value
        applied += 1
    return applied



def replace_skill_objects(raw: str, updated: dict[int, dict], indent: int, obj_indent: int) -> str:
    """Replace existing skill objects in a catalog file without rewriting siblings."""
    import re

    def dump(obj: dict) -> str:
        blob = json.dumps(obj, indent=indent, ensure_ascii=False)
        pad = " " * obj_indent
        return pad + blob.replace("\n", "\n" + pad)

    for sid, obj in updated.items():
        m = re.search("\n" + (" " * obj_indent) + "{\n" + (" " * (obj_indent + indent)) + f'"skillId": {sid},\n', raw)
        if not m:
            raise SystemExit(f"skillId {sid} block not found for surgical replace")
        start = m.start() + 1
        depth = 0
        end = None
        for i, ch in enumerate(raw[start:], start):
            if ch == "{":
                depth += 1
            elif ch == "}":
                depth -= 1
                if depth == 0:
                    end = i
                    break
        if end is None:
            raise SystemExit(f"skillId {sid} unclosed object")
        raw = raw[:start] + dump(obj) + raw[end + 1:]
    json.loads(raw)
    return raw if raw.endswith("\n") else raw + "\n"


NPC_AI_JSON = ROOT / "data/npc-ai-support.json"
ITEM_SKILLS_JSON = ROOT / "data/item-skills.json"


# Skills the zone casts by a code constant rather than through a catalog row.
ZONE_CODE_CAST_IDS = {
    2046: "ZoneWorldPets.PetSummonSkillId (collar summon, Mobius 02000-02099.xml Wolves' Necklace)",
    2025: "WeddingSettings.LargeFireworkSkillId (Mobius custom/events/Wedding/Wedding.java:146-150 doCast(LARGE_FIREWORK))",
    7029: "GM Super Haste (Mobius AdminSuperHaste.java:40 SUPER_HASTE_ID, 07000-07099.xml:240)",
}


def referenced_skill_ids() -> set[int]:
    """Every skill id the server casts: skills.json itself, skill-combat.json, npc-ai-support.json, item-skills.json, code constants."""
    ids = {s["skillId"] for s in json.loads(SKILLS_JSON.read_text())["skills"]} | set(ZONE_CODE_CAST_IDS)
    ids |= {s["skillId"] for s in json.loads(COMBAT_JSON.read_text())["skills"]}
    for npc in json.loads(NPC_AI_JSON.read_text())["npcs"]:
        for value in npc.values():
            if isinstance(value, list):
                ids |= {e["id"] for e in value if isinstance(e, dict) and "id" in e}
    for item in json.loads(ITEM_SKILLS_JSON.read_text())["items"]:
        ids |= {e["skillId"] for e in item.get("effects", []) if "skillId" in e}
    # herbs and newbie/blessing buffs are cast through ZoneWorld.CastBuff, which reads the template's hit/cool time
    def walk(node) -> None:
        if isinstance(node, dict):
            for key, value in node.items():
                if key == "skillId" and isinstance(value, int) and value > 0:
                    ids.add(value)
                else:
                    walk(value)
        elif isinstance(node, list):
            for value in node:
                walk(value)
    # pets.json: baby-pet skills (Mobius BabyPet.castSkill -> useMagic, a real cast)
    for name in ("herbs.json", "newbie-buffs.json", "pets.json"):
        walk(json.loads((ROOT / "data" / name).read_text()))
    actions_path = ROOT / "data" / "summon-actions.json"
    if actions_path.is_file():
        doc = json.loads(actions_path.read_text())
        for names in (doc.get("npcParams") or {}).values():
            for pair in names.values():
                if isinstance(pair, list) and pair and isinstance(pair[0], int) and pair[0] > 0:
                    ids.add(pair[0])
        for rows in (doc.get("petSkills") or {}).values():
            for pair in rows:
                if isinstance(pair, list) and pair and isinstance(pair[0], int) and pair[0] > 0:
                    ids.add(pair[0])
        for sid in doc.get("hardcodedSkillIds") or []:
            if isinstance(sid, int) and sid > 0:
                ids.add(sid)
    return ids


def strip_cast_times(doc: dict, kind: str) -> int:
    """Drop hitTimeMs / coolTimeMs from a secondary catalog (skills.json is the one source). Returns the number removed."""
    n = 0
    def drop(row: dict) -> None:
        nonlocal n
        for key in ("hitTimeMs", "coolTimeMs"):
            if key in row:
                row.pop(key)
                n += 1
    if kind == "combat":
        for row in doc["skills"]:
            drop(row)
    elif kind == "npc":
        for npc in doc["npcs"]:
            for value in npc.values():
                if isinstance(value, list):
                    for e in value:
                        if isinstance(e, dict):
                            drop(e)
    elif kind == "item":
        for item in doc["items"]:
            for e in item.get("effects", []):
                drop(e)
    return n


def new_definition_row(ms: dict) -> dict:
    """A skills.json row for a skill another catalog casts (NPC-only skills), built by the same apply_definition."""
    row = {"skillId": ms["skillId"], "name": ms["name"], "levels": ms["levels"], "passive": False,
           "operateType": "", "targetType": "", "castRange": 0, "reuseDelayMs": 0,
           "levelData": [{"level": i + 1} for i in range(ms["levels"])]}
    apply_definition(row, ms)
    apply_abnormal_levels(row, ms)
    return row


def apply_abnormal_levels(row: dict, ms: dict) -> None:
    """levelData[].abnormalLevel of a newly added skill from its Mobius <abnormalLevel> (scalar or per-rank table)."""
    raw = ms.get("abnormalLevel")
    if raw is None:
        return
    vals = raw if isinstance(raw, list) else [raw] * ms["levels"]
    if len(vals) < ms["levels"]:
        raise SystemExit(f"skill {ms['skillId']}: abnormalLevel does not resolve to {ms['levels']} per-level values ({raw!r})")
    for lv in row["levelData"]:
        lv["abnormalLevel"] = int(vals[lv["level"] - 1])


def sync_cast_times(mobius_dir: Path, check: bool) -> int:
    """skills.json levelData[].hitTimeMs / coolTimeMs for EVERY referenced skill and rank == Mobius; the other catalogs carry none.

    --check (CI, npc-data-check against the pinned datapack) changes nothing and exits 1 on any difference.
    """
    mobius = parse_mobius_skills(mobius_dir)
    doc = json.loads(SKILLS_JSON.read_text())
    have = {s["skillId"] for s in doc["skills"]}
    wanted = referenced_skill_ids()
    absent = sorted(i for i in wanted if i not in mobius)
    # 10001 (Fineage mana potion effect id) is not a Mobius skill and is not cast through the skill catalog.
    absent_known = {10001}
    if [i for i in absent if i not in absent_known]:
        print(f"referenced skill ids absent from Mobius XML: {absent[:30]}", file=sys.stderr)
        return 2
    added = sorted(i for i in wanted if i not in have and i in mobius)
    problems: list[str] = []
    if check:
        if added:
            problems.append(f"skills.json lacks {len(added)} referenced skills: {added[:20]}")
        for row in doc["skills"]:
            ms = mobius.get(row["skillId"])
            if ms is None:
                problems.append(f"skill {row['skillId']} not in Mobius")
                continue
            if "hitTimeMs" in row:
                problems.append(f"skill {row['skillId']}: top-level hitTimeMs (must be per rank in levelData)")
            for key, field in (("hitTimeMs", "hitTime"), ("coolTimeMs", "coolTime")):
                want = mobius_per_level(ms, field)
                got = [d.get(key) for d in row.get("levelData") or []]
                if got != want:
                    bad = [i + 1 for i, (g, w) in enumerate(zip(got, want)) if g != w] or ["count"]
                    problems.append(f"skill {row['skillId']} {key} ranks {bad[:5]}: skills.json {got[:5]} Mobius {want[:5]}")
            magic = mobius_magic_type(ms)
            if (row.get("magicType") or 0) != magic:
                problems.append(
                    f"skill {row['skillId']} magicType skills.json {row.get('magicType') or 0} Mobius {magic}"
                )
        for path, kind in ((COMBAT_JSON, "combat"), (NPC_AI_JSON, "npc"), (ITEM_SKILLS_JSON, "item")):
            n = strip_cast_times(json.loads(path.read_text()), kind)
            if n:
                problems.append(f"{path.name} still stores {n} hitTimeMs/coolTimeMs values (skills.json is the one source)")
        for p in problems[:40]:
            print(p, file=sys.stderr)
        levels = sum(len(r["levelData"]) for r in doc["skills"])
        print(f"cast-times check: skills={len(doc['skills'])} levels={levels} problems={len(problems)}")
        return 1 if problems else 0
    rows = {r["skillId"]: r for r in doc["skills"]}
    for sid in added:
        rows[sid] = new_definition_row(mobius[sid])
    for sid, row in rows.items():
        apply_cast_times(row, mobius[sid])
        if sid in wanted:
            apply_magic_type(row, mobius[sid])
    doc["skills"] = [rows[k] for k in sorted(rows)]
    SKILLS_JSON.write_text(json.dumps(doc, indent=2, ensure_ascii=False) + "\n")
    stripped = 0
    for path, kind, indent in ((COMBAT_JSON, "combat", 1), (NPC_AI_JSON, "npc", 1), (ITEM_SKILLS_JSON, "item", 2)):
        cat = json.loads(path.read_text())
        n = strip_cast_times(cat, kind)
        if n:
            path.write_text(json.dumps(cat, indent=indent, ensure_ascii=False) + "\n")
        stripped += n
    levels = sum(len(r["levelData"]) for r in doc["skills"])
    hit_nz = sum(1 for r in doc["skills"] for d in r["levelData"] if d["hitTimeMs"] > 0)
    cool_nz = sum(1 for r in doc["skills"] for d in r["levelData"] if d["coolTimeMs"] > 0)
    cool_sk = sum(1 for r in doc["skills"] if any(d["coolTimeMs"] > 0 for d in r["levelData"]))
    print(f"skills={len(doc['skills'])} added={len(added)} levels={levels} levels_hit>0={hit_nz} "
          f"levels_cool>0={cool_nz} skills_cool>0={cool_sk} stripped_from_other_catalogs={stripped}")
    return 0


def self_test() -> int:
    """Remark 5 of review r3: the scalar, table, absent and table-without-element forms of hitTime / coolTime."""
    import tempfile
    xml = """<list>
<skill id="1" levels="3" name="Scalar"><hitTime>1080</hitTime><coolTime>720</coolTime></skill>
<skill id="2" levels="3" name="Table"><table name="#coolTime">440 440 391</table><hitTime>1360</hitTime><coolTime>#coolTime</coolTime></skill>
<skill id="3" levels="2" name="Absent"><hitTime>4000</hitTime></skill>
<skill id="4" levels="2" name="TableNoElement"><table name="#coolTime">500 600</table><hitTime>100</hitTime></skill>
<skill id="5" levels="3" name="ShortTable"><table name="#hitTime">1 2</table><hitTime>#hitTime</hitTime></skill>
</list>"""
    with tempfile.TemporaryDirectory() as d:
        Path(d, "t.xml").write_text(xml)
        ms = parse_mobius_skills(Path(d))
    def row(sid):
        r = {"skillId": sid, "hitTimeMs": 9, "levelData": [{"level": i + 1} for i in range(ms[sid]["levels"])]}
        apply_cast_times(r, ms[sid])
        assert "hitTimeMs" not in r, r
        return [(x["hitTimeMs"], x["coolTimeMs"]) for x in r["levelData"]]
    assert row(1) == [(1080, 720)] * 3, row(1)
    assert row(2) == [(1360, 440), (1360, 440), (1360, 391)], row(2)
    assert row(3) == [(4000, 0)] * 2, row(3)
    assert row(4) == [(100, 0)] * 2, row(4)  # Mobius only reads a table the element names
    assert row(5) == [(1, 0), (2, 0), (2, 0)], row(5)  # resolve() repeats the last entry of a short table
    print("self-test ok: scalar, table, absent, table-without-element, short table")
    return 0


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--mobius", type=Path, default=DEFAULT_SKILLS)
    ap.add_argument("--family-root", type=int, action="append", default=[])
    ap.add_argument("--class-ids", type=str, default="")
    ap.add_argument("--all", action="store_true")
    ap.add_argument("--snapshot-only", action="store_true")
    ap.add_argument(
        "--cast-times",
        action="store_true",
        help="write levelData[].hitTimeMs/coolTimeMs (explicit 0 when Mobius has none) for EVERY referenced skill and rank, "
             "add skills other catalogs cast, strip hit/cool from skill-combat/npc-ai-support/item-skills",
    )
    ap.add_argument("--check", action="store_true", help="with --cast-times: verify only (CI), exit 1 on drift")
    ap.add_argument("--self-test", action="store_true", help="hitTime/coolTime parse forms (scalar, table, absent)")
    args = ap.parse_args()

    if args.self_test:
        return self_test()
    if args.cast_times:
        return sync_cast_times(args.mobius, args.check)

    classes = {c["classId"]: c for c in json.loads(CLASSES.read_text())["classes"]}
    selected: set[int] = set()
    if args.all:
        selected = set(classes)
    if args.class_ids:
        selected.update(int(x) for x in args.class_ids.split(",") if x.strip())
    for root in args.family_root:
        selected.update(descendants(classes, root))
    if not selected:
        print("select --family-root, --class-ids, or --all", file=sys.stderr)
        return 2

    skill_ids = family_skill_ids(selected)
    mobius = parse_mobius_skills(args.mobius)
    missing = sorted(sid for sid in skill_ids if sid not in mobius)
    if missing:
        print(f"Mobius XML missing skill ids {missing[:20]}", file=sys.stderr)
        return 2

    skills_doc = json.loads(SKILLS_JSON.read_text())
    combat_doc = json.loads(COMBAT_JSON.read_text())
    skills_by = {s["skillId"]: s for s in skills_doc["skills"]}
    combat_by = {s["skillId"]: s for s in combat_doc["skills"]}

    def_changed = combat_changed = 0
    def_ids: list[int] = []
    combat_ids: list[int] = []
    if not args.snapshot_only:
        skills_raw = SKILLS_JSON.read_text()
        combat_raw = COMBAT_JSON.read_text()
        for sid in sorted(skill_ids):
            ms = mobius[sid]
            if sid in skills_by:
                ch = apply_definition(skills_by[sid], ms)
                if ch:
                    def_changed += 1
                    def_ids.append(sid)
            if sid in combat_by:
                ch = apply_combat(combat_by[sid], ms)
                if ch:
                    combat_changed += 1
                    combat_ids.append(sid)
        apply_retail_overrides(skills_by)
        if def_ids:
            SKILLS_JSON.write_text(replace_skill_objects(skills_raw, {sid: skills_by[sid] for sid in def_ids}, indent=2, obj_indent=4))
        if combat_ids:
            COMBAT_JSON.write_text(replace_skill_objects(combat_raw, {sid: combat_by[sid] for sid in combat_ids}, indent=1, obj_indent=2))

    # snapshots: merge selected family into existing files
    def_snap = json.loads(DEF_SNAP.read_text()) if DEF_SNAP.exists() else {"skills": []}
    combat_snap = json.loads(COMBAT_SNAP.read_text()) if COMBAT_SNAP.exists() else {"skills": []}
    if isinstance(def_snap, list):
        def_snap = {"skills": def_snap}
    if isinstance(combat_snap, list):
        combat_snap = {"skills": combat_snap}
    def_map = {s["skillId"]: s for s in def_snap.get("skills", [])}
    combat_map = {s["skillId"]: s for s in combat_snap.get("skills", [])}

    for sid in sorted(skill_ids):
        if sid in skills_by:
            def_map[sid] = definition_snapshot_row(mobius[sid])
        if sid in combat_by:
            combat_map[sid] = combat_snapshot_row(combat_by[sid], mobius[sid])
    apply_retail_overrides(skills_by, def_map)

    def_snap["skills"] = [def_map[k] for k in sorted(def_map)]
    combat_snap["skills"] = [combat_map[k] for k in sorted(combat_map)]
    DEF_SNAP.parent.mkdir(parents=True, exist_ok=True)
    DEF_SNAP.write_text(json.dumps(def_snap, separators=(",", ":"), ensure_ascii=True) + "\n")
    COMBAT_SNAP.write_text(json.dumps(combat_snap, separators=(",", ":"), ensure_ascii=True) + "\n")

    print(f"skills={len(skill_ids)} definitions_updated={def_changed} combat_updated={combat_changed} "
          f"def_snap={len(def_snap['skills'])} combat_snap={len(combat_snap['skills'])}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

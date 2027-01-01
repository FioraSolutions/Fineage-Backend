#!/usr/bin/env python3
"""Sync skill-passives.json (PR A) and optionally skill-stat-effects.json (PR B) from pinned aCis XML.

Single sync entry point; passives-only is the default for PR A.

Usage:
  sync_acis_skill_stat_funcs.py --check
  sync_acis_skill_stat_funcs.py --write
  sync_acis_skill_stat_funcs.py --check --include-pvp-damage   # #1624 PR A1
  sync_acis_skill_stat_funcs.py --check --include-stat-effects   # PR B
  # #1624 A2: passive sync includes gainHp (→ healEffect) and NPC race pAtk/pDef; also merges those
  # funcs into data/skill-stat-effects.json for active skills.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"
PASSIVES_JSON = ROOT / "data/skill-passives.json"
STAT_EFFECTS_JSON = ROOT / "data/skill-stat-effects.json"
SKILLS_JSON = ROOT / "data/skills.json"
SKILL_EFFECTS_JSON = ROOT / "data/skill-effects.json"

sys.path.insert(0, str(Path(__file__).resolve().parent))
from skill_stat_func_core import (  # noqa: E402
    A2_HEAL_AND_RACE_STATS,
    NPC_RACE_STAT_NAMES,
    PVP_DAMAGE_STAT_NAMES as PVP_DAMAGE_STATS,
    SkillStatFuncError,
    collect_stat_funcs,
    collect_stat_funcs_for_stats,
    effects_equal,
    is_passive_skill,
    load_acis_skill_index,
    normalize_effects_for_write,
    split_combat_and_base_stat_effects,
    WEAPON_VULN_STAT_NAMES,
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

# Mobius weapon defenceTraits keys superseded by aCis *WpnVuln on the same passive row.
_WPN_VULN_TRAIT_OVERLAP = {
    "bow": "bowWpnVuln",
    "sword": "swordWpnVuln",
    "blunt": "bluntWpnVuln",
    "dagger": "daggerWpnVuln",
    "pole": "poleWpnVuln",
    "dual": "dualWpnVuln",
    "dualfist": "dualFistWpnVuln",
    "fist": "dualFistWpnVuln",
}

# skill-effects.json effect names that duplicate skill-stat-effects.json stat keys (runtime stat pipeline).
_STAT_TO_EFFECT_NAME: dict[str, str] = {
    "maxHp": "MaxHp",
    "maxMp": "MaxMp",
    "maxCp": "MaxCp",
}

# Mobius skill-effects.json DefenceTrait weapon keys superseded by aCis *WpnVuln in skill-stat-effects.json.
_WPN_VULN_STAT_TO_EFFECT_TRAIT: dict[str, tuple[str, ...]] = {
    "bowWpnVuln": ("BOW",),
    "swordWpnVuln": ("SWORD",),
    "bluntWpnVuln": ("BLUNT",),
    "daggerWpnVuln": ("DAGGER",),
    "dualWpnVuln": ("DUAL",),
    "dualFistWpnVuln": ("DUALFIST", "FIST"),
    "poleWpnVuln": ("POLE",),
    "bigSwordWpnVuln": ("SWORD", "BIGSWORD"),
    "bigBluntWpnVuln": ("BLUNT", "BIGBLUNT"),
}

_STAT_EFFECTS_REFERENCE = (
    "Combat stat functions inside <for> / nested <effect> of non-passive Interlude skills, transcribed from "
    "pinned ref/acis-382-stable/data/xml/skills. values are per skill level (index 0 = level 1). "
    "'order' is the aCis func order attribute (0x10 SET, 0x30 MUL, 0x40 ADD). "
    "'position' = <player front|behind> (side = neither); 'using' = <using kind> on the func or skill weapon gate."
)

_MOBIUS_RACE_WEAKNESS_TRAITS = {
    "bug_weakness",
    "animal_weakness",
    "plant_weakness",
    "beast_weakness",
    "dragon_weakness",
}


def _strip_race_weakness_traits(row: dict, effects: list[dict]) -> None:
    stats = {e.get("stat") for e in effects}
    if not stats.intersection(NPC_RACE_STAT_NAMES):
        return
    traits = row.get("defenceTraits")
    if not isinstance(traits, dict):
        return
    for key in list(traits):
        if key in _MOBIUS_RACE_WEAKNESS_TRAITS:
            del traits[key]
    if not traits:
        row.pop("defenceTraits", None)


def _strip_trait_overlap(row: dict, effects: list[dict]) -> None:
    stats = {e.get("stat") for e in effects}
    traits = row.get("defenceTraits")
    if not isinstance(traits, dict):
        return
    for trait_key, vuln_stat in _TRAIT_VULN_OVERLAP.items():
        if vuln_stat in stats and trait_key in traits:
            del traits[trait_key]
    for trait_key, vuln_stat in _WPN_VULN_TRAIT_OVERLAP.items():
        if vuln_stat in stats and trait_key in traits:
            del traits[trait_key]
    if not traits:
        row.pop("defenceTraits", None)


def _parse_skill_using_kinds(skill) -> list[str] | None:
    cond = skill.find("cond")
    if cond is not None:
        for node in cond.iter():
            if node is cond:
                continue
            if node.tag.split("}")[-1] == "using" and node.get("kind"):
                kinds = [k.strip().upper() for k in re.split(r"[\s,]+", node.get("kind") or "") if k.strip()]
                if kinds:
                    return kinds
    for node in skill:
        if node.tag.split("}")[-1] != "set":
            continue
        if node.get("name") != "weaponsAllowed":
            continue
        raw = (node.get("val") or "").replace(" ", "")
        kinds = [k.upper() for k in raw.split(",") if k]
        return kinds or None
    return None


def _interlude_skill_ids() -> set[int]:
    doc = json.loads(SKILLS_JSON.read_text())
    return {int(s["skillId"]) for s in doc.get("skills", [])}


def _build_active_stat_row(skill) -> dict:
    sid = int(skill.get("id"))
    levels = int(skill.get("levels") or 1)
    effects = normalize_effects_for_write(collect_stat_funcs(skill))
    row: dict = {"skillId": sid, "name": skill.get("name") or "", "levels": levels, "effects": effects}
    skill_using = _parse_skill_using_kinds(skill)
    if skill_using and not any(e.get("using") for e in effects):
        row["using"] = skill_using
    return row


def _stats_in_row(row: dict) -> set[str]:
    return {str(e.get("stat")) for e in row.get("effects") or [] if e.get("stat")}


def _strip_double_skill_effects(
    synced_skill_ids: set[int],
    stat_by_id: dict[int, dict],
    write: bool,
) -> list[tuple[int, str]]:
    """Remove skill-effects rows that would double-apply stats already in skill-stat-effects.json."""
    doc = json.loads(SKILL_EFFECTS_JSON.read_text())
    rows: list[dict] = doc.get("skills", [])
    by_id = {int(r["skillId"]): r for r in rows}
    violations: list[tuple[int, str]] = []
    stripped = 0
    for sid in sorted(synced_skill_ids):
        stat_row = stat_by_id.get(sid)
        if not stat_row:
            continue
        stats = _stats_in_row(stat_row)
        overlap_names = {_STAT_TO_EFFECT_NAME[s] for s in stats if s in _STAT_TO_EFFECT_NAME}
        if not overlap_names:
            continue
        eff_row = by_id.get(sid)
        if not eff_row:
            continue
        before = eff_row.get("effects") or []
        after = [e for e in before if (e.get("name") or "") not in overlap_names]
        if len(after) == len(before):
            continue
        removed = {e.get("name") for e in before if (e.get("name") or "") in overlap_names}
        violations.append((sid, f"skill-effects duplicates stat sync: removed {sorted(removed)}"))
        if write:
            if after:
                eff_row["effects"] = after
            else:
                rows = [r for r in rows if int(r["skillId"]) != sid]
                by_id.pop(sid, None)
            stripped += 1
    if write and stripped:
        doc["skills"] = sorted(rows, key=lambda r: int(r["skillId"]))
        SKILL_EFFECTS_JSON.write_text(json.dumps(doc, indent=1, ensure_ascii=False) + "\n")
        print(f"stripped duplicate skill-effects rows for {stripped} skills")
    return violations


def _strip_wpn_vuln_defence_trait_overlap(
    stat_by_id: dict[int, dict],
    write: bool,
) -> list[tuple[int, str]]:
    """Strip Mobius DefenceTrait weapon keys when the same skill has aCis *WpnVuln stat funcs."""
    doc = json.loads(SKILL_EFFECTS_JSON.read_text())
    rows: list[dict] = doc.get("skills", [])
    by_id = {int(r["skillId"]): r for r in rows}
    violations: list[tuple[int, str]] = []
    touched = 0
    for sid in sorted(stat_by_id):
        stats = _stats_in_row(stat_by_id[sid]) & WEAPON_VULN_STAT_NAMES
        if not stats:
            continue
        trait_keys: set[str] = set()
        for stat in stats:
            trait_keys.update(_WPN_VULN_STAT_TO_EFFECT_TRAIT.get(stat, ()))
        if not trait_keys:
            continue
        eff_row = by_id.get(sid)
        if not eff_row:
            continue
        before = eff_row.get("effects") or []
        changed = False
        after: list[dict] = []
        for e in before:
            if (e.get("name") or "") != "DefenceTrait":
                after.append(e)
                continue
            overlap = {k for k in trait_keys if k in e}
            if not overlap:
                after.append(e)
                continue
            if not write:
                violations.append(
                    (sid, f"skill-effects DefenceTrait {sorted(overlap)} overlaps *WpnVuln stat sync")
                )
                after.append(e)
                continue
            trimmed = {k: v for k, v in e.items() if k not in overlap}
            meta = {k for k in trimmed if k in ("name", "scope")}
            if len(trimmed) <= len(meta):
                changed = True
                continue
            after.append(trimmed)
            changed = True
        if not changed:
            continue
        touched += 1
        if write:
            if after:
                eff_row["effects"] = after
            else:
                rows = [r for r in rows if int(r["skillId"]) != sid]
                by_id.pop(sid, None)
    if write and touched:
        doc["skills"] = sorted(rows, key=lambda r: int(r["skillId"]))
        SKILL_EFFECTS_JSON.write_text(json.dumps(doc, indent=1, ensure_ascii=False) + "\n")
        print(f"stripped DefenceTrait weapon overlap for {touched} skills in skill-effects.json")
    return violations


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
            # Skill 4416 mixes race pDef with weapon vuln stats still out of scope for full collect.
            try:
                partial = normalize_effects_for_write(
                    collect_stat_funcs_for_stats(skill, A2_HEAL_AND_RACE_STATS)
                )
            except SkillStatFuncError as e2:
                blocked.append((sid, e2.message))
                continue
            if not partial:
                blocked.append((sid, e.message))
                continue
            want_combat = _merge_a2_effects(row.get("effects") or [], partial)
            want_base = row.get("baseStatEffects") or []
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
                _strip_race_weakness_traits(row, want_combat)
                if any((e.get("stat") or "").startswith("pDef-") for e in want_combat):
                    row.pop("defenceTraits", None)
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


def _merge_a2_effects(have: list[dict], want_a2: list[dict]) -> list[dict]:
    """Replace A2 stat rows in document order; append any new A2 stats missing from *have*."""
    want_by_stat = {e.get("stat"): e for e in want_a2 if e.get("stat")}
    out: list[dict] = []
    seen_a2: set[str] = set()
    for e in have:
        stat = e.get("stat")
        if stat in A2_HEAL_AND_RACE_STATS:
            seen_a2.add(stat)
            if stat in want_by_stat:
                out.append(want_by_stat[stat])
        else:
            out.append(e)
    for e in want_a2:
        stat = e.get("stat")
        if stat and stat not in seen_a2:
            out.append(e)
    return out


def sync_stat_effects_a2(check: bool, write: bool) -> int:
    """Merge aCis gainHp/healEffect and NPC race funcs into skill-stat-effects.json (#1624 A2)."""
    acis = load_acis_skill_index(ACIS_SKILLS)
    doc = json.loads(STAT_EFFECTS_JSON.read_text())
    changed: list[int] = []
    blocked: list[tuple[int, str]] = []

    for row in doc["skills"]:
        sid = int(row["skillId"])
        skill = acis.get(sid)
        if skill is None:
            continue
        try:
            want_a2 = normalize_effects_for_write(collect_stat_funcs_for_stats(skill, A2_HEAL_AND_RACE_STATS))
        except SkillStatFuncError as e:
            blocked.append((sid, e.message))
            continue
        have = row.get("effects") or []
        have_a2 = [e for e in have if (e.get("stat") or "") in A2_HEAL_AND_RACE_STATS]
        if effects_equal(have_a2, want_a2):
            continue
        changed.append(sid)
        if write:
            want = _merge_a2_effects(have, want_a2)
            if want:
                row["effects"] = want
            elif "effects" in row:
                row["effects"] = []

    if blocked:
        print("A2 stat-effects blocked:", file=sys.stderr)
        for sid, reason in sorted(blocked):
            print(f"  skill {sid}: {reason}", file=sys.stderr)
        return 1

    if changed:
        print(f"stat-effects A2 would change ({len(changed)} skills): {sorted(changed)}")
    else:
        print("stat-effects A2: OK")

    if check and changed:
        return 1
    if write and changed:
        STAT_EFFECTS_JSON.write_text(json.dumps(doc, indent=1, ensure_ascii=False) + "\n")
        print(f"wrote {STAT_EFFECTS_JSON}")
    return 0


def sync_stat_effects(check: bool, write: bool) -> int:
    acis = load_acis_skill_index(ACIS_SKILLS)
    interlude = _interlude_skill_ids()
    doc = json.loads(STAT_EFFECTS_JSON.read_text())
    rows: list[dict] = doc.get("skills", [])
    by_id = {int(r["skillId"]): r for r in rows}

    changed: list[int] = []
    inserts: list[int] = []
    blocked: list[tuple[int, str]] = []
    mobius_only: list[int] = []
    diffs: list[tuple[int, list, list]] = []

    for row in rows:
        sid = int(row["skillId"])
        skill = acis.get(sid)
        if skill is None:
            mobius_only.append(sid)
            continue
        if is_passive_skill(skill):
            blocked.append((sid, f"aCis operateType={operate_type(skill)!r} is passive (belongs in skill-passives.json)"))
            continue
        try:
            want = _build_active_stat_row(skill)
        except SkillStatFuncError as e:
            blocked.append((sid, e.message))
            continue
        have_effects = row.get("effects") or []
        want_effects = want.get("effects") or []
        meta_changed = (
            int(row.get("levels", 0)) != want["levels"]
            or (row.get("name") or "") != want["name"]
            or row.get("using") != want.get("using")
        )
        if not effects_equal(have_effects, want_effects) and (want_effects or have_effects):
            changed.append(sid)
            diffs.append((sid, have_effects, want_effects))
        elif meta_changed and want_effects:
            changed.append(sid)
        if write and sid in changed:
            row.clear()
            row.update(want)

    for sid, sk in acis.items():
        if sid not in interlude or sid in by_id:
            continue
        if is_passive_skill(sk):
            continue
        try:
            want = _build_active_stat_row(sk)
        except SkillStatFuncError as e:
            print(f"insert blocked skill {sid}: {e.message}", file=sys.stderr)
            continue
        if not want.get("effects"):
            continue
        inserts.append(sid)
        if write:
            rows.append(want)
            by_id[sid] = want

    if mobius_only:
        print(
            "stat-effects MOBIUS_ONLY (unchanged — no row in pinned aCis XML):",
            sorted(mobius_only),
            file=sys.stderr,
        )
    if blocked:
        print("stat-effects OUT_OF_SCOPE (unchanged):", file=sys.stderr)
        for sid, reason in sorted(blocked)[:80]:
            print(f"  skill {sid}: {reason}", file=sys.stderr)
        if len(blocked) > 80:
            print(f"  ... and {len(blocked) - 80} more", file=sys.stderr)

    all_touched = set(changed) | set(inserts)
    double_violations = _strip_double_skill_effects(all_touched, by_id, write=False)
    wpn_trait_violations = _strip_wpn_vuln_defence_trait_overlap(by_id, write=False)
    if double_violations and check:
        print("DOUBLE_EFFECT skill-effects vs skill-stat-effects:", file=sys.stderr)
        for sid, msg in double_violations[:40]:
            print(f"  skill {sid}: {msg}", file=sys.stderr)
    if wpn_trait_violations and check:
        print("WPN_VULN vs DefenceTrait (skill-effects):", file=sys.stderr)
        for sid, msg in wpn_trait_violations[:40]:
            print(f"  skill {sid}: {msg}", file=sys.stderr)

    if inserts:
        print(f"stat-effects would insert ({len(inserts)} skills): {sorted(inserts)}")
    if changed:
        print(f"stat-effects would change ({len(changed)} skills): {sorted(changed)}")
        for sid, have, want in diffs[:15]:
            print(f"  skill {sid} effects: {len(have)} -> {len(want)} funcs")
        if len(diffs) > 15:
            print(f"  ... {len(diffs) - 15} more effect diffs")
    if not inserts and not changed and not double_violations and not wpn_trait_violations:
        print("stat-effects: OK (in-scope rows match aCis)")

    rc = 0
    if check and (changed or inserts or double_violations or wpn_trait_violations):
        rc = 1
    if write and (changed or inserts):
        doc["reference"] = _STAT_EFFECTS_REFERENCE
        doc["skills"] = sorted(rows, key=lambda r: int(r["skillId"]))
        STAT_EFFECTS_JSON.write_text(json.dumps(doc, indent=1, ensure_ascii=False) + "\n")
        print(f"wrote {STAT_EFFECTS_JSON}")
    if write and (changed or inserts or wpn_trait_violations):
        _strip_double_skill_effects(all_touched, by_id, write=True)
        _strip_wpn_vuln_defence_trait_overlap(by_id, write=True)
    return rc


def _merge_pvp_damage_effects(have: list[dict], want_pvp: list[dict]) -> list[dict]:
    """Replace PvP dmg rows in document order; append any new PvP stats missing from *have*."""
    want_by_stat = {e.get("stat"): e for e in want_pvp if e.get("stat")}
    out: list[dict] = []
    seen_pvp: set[str] = set()
    for e in have:
        stat = e.get("stat")
        if stat in PVP_DAMAGE_STATS:
            seen_pvp.add(stat)
            if stat in want_by_stat:
                out.append(want_by_stat[stat])
        else:
            out.append(e)
    for e in want_pvp:
        stat = e.get("stat")
        if stat and stat not in seen_pvp:
            out.append(e)
    return out


def sync_pvp_damage_stats(check: bool, write: bool) -> int:
    """Merge aCis PvP damage <for> funcs into existing skill-passives / skill-stat-effects rows (#1624 A1)."""
    acis = load_acis_skill_index(ACIS_SKILLS)
    changed: list[int] = []
    blocked: list[tuple[int, str]] = []

    for json_path in (PASSIVES_JSON, STAT_EFFECTS_JSON):
        doc = json.loads(json_path.read_text())
        file_changed: list[int] = []
        for row in doc["skills"]:
            sid = int(row["skillId"])
            skill = acis.get(sid)
            if skill is None:
                continue
            try:
                want_pvp = normalize_effects_for_write(collect_stat_funcs_for_stats(skill, PVP_DAMAGE_STATS))
            except SkillStatFuncError as e:
                blocked.append((sid, e.message))
                continue
            have = row.get("effects") or []
            want = _merge_pvp_damage_effects(have, want_pvp)
            if effects_equal(have, want):
                continue
            file_changed.append(sid)
            if write:
                if want:
                    row["effects"] = want
                elif "effects" in row:
                    row["effects"] = []
        if write and file_changed:
            json_path.write_text(json.dumps(doc, indent=1, ensure_ascii=False) + "\n")
        changed.extend(file_changed)

    if blocked:
        print("PVP_DAMAGE blocked:", file=sys.stderr)
        for sid, reason in sorted(blocked):
            print(f"  skill {sid}: {reason}", file=sys.stderr)
        return 1

    if changed:
        print(f"pvp-damage would change ({len(changed)} skills): {sorted(set(changed))}")
    else:
        print("pvp-damage: OK (rows match aCis PvP dmg funcs)")

    if check and changed:
        return 1
    return 0


def operate_type(skill) -> str:
    from skill_stat_func_core import operate_type as ot

    return ot(skill)


ACIS_STAT_EFFECTS_SCOPE_STAT = "skillMastery"
# Mobius-only mastery stats superseded by aCis skillMastery (#1624 PR B).
_MOBius_MASTERY_LEGACY_STATS = frozenset({"skillCritical", "skillCriticalProbability"})


def _acis_active_skill_mastery_rows(acis: dict[int, object]) -> dict[int, list[dict]]:
    out: dict[int, list[dict]] = {}
    for sid, skill in acis.items():
        if is_passive_skill(skill):
            continue
        try:
            effects = [e for e in collect_stat_funcs(skill) if e.get("stat") == ACIS_STAT_EFFECTS_SCOPE_STAT]
        except SkillStatFuncError:
            continue
        if effects:
            out[sid] = normalize_effects_for_write(effects)
    return out


def sync_stat_effects_skill_mastery(check: bool, write: bool) -> int:
    acis = load_acis_skill_index(ACIS_SKILLS)
    want_by_id = _acis_active_skill_mastery_rows(acis)
    doc = json.loads(STAT_EFFECTS_JSON.read_text())
    rows: list[dict] = doc["skills"]
    by_id = {int(r["skillId"]): r for r in rows}

    changed: list[int] = []
    blocked: list[tuple[int, str]] = []

    for sid, want_effects in sorted(want_by_id.items()):
        skill = acis.get(sid)
        if skill is None:
            blocked.append((sid, "skill missing in index"))
            continue
        try:
            all_effects = normalize_effects_for_write(collect_stat_funcs(skill))
            want_combat, _ = split_combat_and_base_stat_effects(all_effects)
            want_skillmastery = [e for e in want_combat if e.get("stat") == ACIS_STAT_EFFECTS_SCOPE_STAT]
        except SkillStatFuncError as e:
            blocked.append((sid, e.message))
            continue
        if want_skillmastery != want_effects:
            blocked.append((sid, "internal skillMastery extract mismatch"))
            continue
        row = by_id.get(sid)
        if row is None:
            blocked.append((sid, "no skill-stat-effects.json row (out of PR B scope to add)"))
            continue
        have = row.get("effects") or []
        other = [
            e
            for e in have
            if e.get("stat") != ACIS_STAT_EFFECTS_SCOPE_STAT and e.get("stat") not in _MOBIus_MASTERY_LEGACY_STATS
        ]
        merged = other + want_effects
        if effects_equal(have, merged):
            continue
        changed.append(sid)
        if write:
            row["effects"] = merged

    if blocked:
        print("STAT_EFFECTS_BLOCKED:", file=sys.stderr)
        for sid, reason in blocked:
            print(f"  skill {sid}: {reason}", file=sys.stderr)

    if changed:
        print(f"stat-effects skillMastery would change ({len(changed)} skills): {sorted(changed)}")
    else:
        print("stat-effects skillMastery: OK")

    if check and (changed or blocked):
        return 1
    if write and changed:
        STAT_EFFECTS_JSON.write_text(json.dumps(doc, indent=1, ensure_ascii=False) + "\n")
        print(f"wrote {STAT_EFFECTS_JSON}")
    return 0


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--write", action="store_true")
    ap.add_argument("--include-stat-effects", action="store_true", help="PR B: also sync skill-stat-effects.json")
    ap.add_argument("--include-pvp-damage", action="store_true", help="#1624 A1: sync PvP damage funcs in both JSON catalogs")
    args = ap.parse_args()
    if args.check == args.write:
        ap.error("specify exactly one of --check or --write")
    if not ACIS_SKILLS.is_dir():
        print(f"missing aCis skills dir {ACIS_SKILLS}", file=sys.stderr)
        return 2
    rc = sync_passives(check=args.check, write=args.write)
    if args.include_stat_effects:
        rc |= sync_stat_effects(check=args.check, write=args.write)
        rc |= sync_stat_effects_skill_mastery(check=args.check, write=args.write)
    else:
        rc |= sync_stat_effects_a2(check=args.check, write=args.write)
    if args.include_pvp_damage:
        rc |= sync_pvp_damage_stats(check=args.check, write=args.write)
    return rc


if __name__ == "__main__":
    raise SystemExit(main())
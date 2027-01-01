#!/usr/bin/env python3
"""Patch debuff land-rate metadata in data/skills.json from Mobius CT0 Interlude XML.

Source of truth: L2J_Mobius_CT_0_Interlude/dist/game/data/stats/skills/*.xml
(same parser as sync_skill_defs_from_mobius.py — value-level tables + toLevel).

Registry: data/debuff-land-rate-guaranteed.json (minusOneSkillIds + per-id Mobius sources).
Every activateRate:-1 must be listed with a documented reason.

aCis rolling debuffs (data/debuff-land-rate-acis-audit.json recommendation
migrate_to_rolling_in_pr_b2) skip Mobius activateRate/basicProperty sync; gaps use
effectPower/effectType/levelDepend like Fineage.Game.DebuffLandMetadata (PR B2).

Surgical writes only (replace_skill_objects); never reformat the whole catalog.

Usage:
  sync_debuff_land_meta_from_mobius.py <mobius-skills-dir>
  sync_debuff_land_meta_from_mobius.py --check <mobius-skills-dir>
  sync_debuff_land_meta_from_mobius.py --verify-idempotent <mobius-skills-dir>
  sync_debuff_land_meta_from_mobius.py --content-diff-report <baseline.json> <mobius-dir>
  sync_debuff_land_meta_from_mobius.py --self-test
"""
from __future__ import annotations

import json
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SKILLS_JSON = ROOT / "data" / "skills.json"
GUARANTEED_JSON = ROOT / "data/debuff-land-rate-guaranteed.json"
ACIS_AUDIT_JSON = ROOT / "data/debuff-land-rate-acis-audit.json"
ACIS_EFFECT_ZONE_DEBUFF_JSON = ROOT / "data/acis-effect-zone-debuff-skills.json"

sys.path.insert(0, str(Path(__file__).resolve().parent))
import sync_skill_defs_from_mobius as mobius  # noqa: E402

LAND_META_KEYS = frozenset({"activateRate", "basicProperty", "lvlBonusRate", "trait"})


def load_guaranteed_registry() -> tuple[set[int], dict[str, dict]]:
    if not GUARANTEED_JSON.is_file():
        raise SystemExit(f"missing {GUARANTEED_JSON}")
    data = json.loads(GUARANTEED_JSON.read_text())
    ids = {int(x) for x in data.get("minusOneSkillIds", [])}
    sources = {str(k): v for k, v in (data.get("sources") or {}).items()}
    missing_docs = sorted(i for i in ids if str(i) not in sources)
    if missing_docs:
        raise SystemExit(
            f"debuff-land-rate-guaranteed.json: minusOneSkillIds missing sources for {missing_docs[:10]}"
        )
    return ids, sources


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


def mobius_has_positive_rate(rates: list[int] | None) -> bool:
    return rates is not None and any(int(r) > 0 for r in rates)


def load_acis_effect_zone_debuff_skill_ids() -> set[int]:
    if not ACIS_EFFECT_ZONE_DEBUFF_JSON.is_file():
        return set()
    data = json.loads(ACIS_EFFECT_ZONE_DEBUFF_JSON.read_text())
    return {int(x) for x in data.get("skillIds") or []}


def load_acis_rolling_skill_ids() -> set[int]:
    ids: set[int] = set()
    if ACIS_AUDIT_JSON.is_file():
        audit = json.loads(ACIS_AUDIT_JSON.read_text())
        ids.update(
            int(sid)
            for sid, row in (audit.get("entries") or {}).items()
            if row.get("recommendation") == "migrate_to_rolling_in_pr_b2"
        )
    ids.update(load_acis_effect_zone_debuff_skill_ids())
    return ids


def check_acis_effect_zone_debuff_registry(acis_rolling: set[int]) -> list[str]:
    """Effect-zone NPC debuffs must use aCis rolling land metadata (Mobius basicProperty is documented drift only)."""
    problems: list[str] = []
    if not ACIS_EFFECT_ZONE_DEBUFF_JSON.is_file():
        return problems
    data = json.loads(ACIS_EFFECT_ZONE_DEBUFF_JSON.read_text())
    for sid in sorted(int(x) for x in data.get("skillIds") or []):
        if sid not in acis_rolling:
            problems.append(
                f"skill {sid}: listed in {ACIS_EFFECT_ZONE_DEBUFF_JSON.name} "
                "but missing migrate_to_rolling_in_pr_b2 in debuff-land-rate-acis-audit.json"
            )
        entry = (data.get("mobiusLandMetaNotAuthoritative") or {}).get(str(sid))
        if not entry:
            problems.append(f"skill {sid}: missing mobiusLandMetaNotAuthoritative doc in effect-zone registry")
    return problems


def effect_power_at(row: dict, level_idx: int = 0) -> int | None:
    ep = row.get("effectPower")
    if ep is None:
        return None
    if isinstance(ep, list):
        if not ep:
            return None
        idx = min(level_idx, len(ep) - 1)
        return int(ep[idx])
    return int(ep)


def uses_per_effect_land(row: dict) -> bool:
    for tpl in row.get("landEffectTemplates") or []:
        power = tpl.get("resolvedEffectPower")
        et = (tpl.get("resolvedEffectType") or "").strip()
        if power is not None and int(power) > 0 and et:
            return True
    return False


def rolls_despite_minus_one_activate_rate(row: dict, minus_one: set[int]) -> bool:
    sid = int(row["skillId"])
    if sid not in minus_one or row.get("activateRate") != -1:
        return False
    return (
        (effect_power_at(row, 0) or 0) > 0
        and bool((row.get("effectType") or "").strip())
        and "levelDepend" in row
    )


def acis_land_metadata_gap(row: dict, minus_one: set[int]) -> str | None:
    if uses_per_effect_land(row):
        return None
    if rolls_despite_minus_one_activate_rate(row, minus_one):
        pass
    else:
        ar = row.get("activateRate")
        if ar is None:
            return "missing activateRate"
        if isinstance(ar, list):
            if any(int(r) < 0 for r in ar):
                return "invalid activateRate"
        elif int(ar) < 0:
            return "invalid activateRate"
    if (effect_power_at(row, 0) or 0) <= 0:
        return "missing effectPower for calcSkillSuccess"
    if not (row.get("effectType") or "").strip():
        return "missing effectType for calcSkillSuccess"
    if "levelDepend" not in row:
        return "missing levelDepend for calcSkillSuccess"
    return None


def _land_rate_level_gaps(
    row: dict,
    ar,
    *,
    require_magic_level: bool = True,
    validate_activate_rate: bool = True,
) -> str | None:
    ldata = row.get("levelData") or []
    if not ldata:
        return "missing levelData"
    rates = None
    if validate_activate_rate and ar is not None:
        rates = ar if isinstance(ar, list) else [int(ar)] * len(ldata)
    for i, lv in enumerate(ldata):
        if require_magic_level and int(lv.get("magicLevel") or 0) <= 0:
            return f"missing magicLevel level {i + 1}"
        if rates is not None and i < len(rates) and int(rates[i]) < 0:
            return f"invalid activateRate level {i + 1}"
    return None


def land_rate_gap(row: dict, minus_one: set[int], acis_rolling: set[int] | None = None) -> str | None:
    if not row.get("isDebuff"):
        return None
    if acis_rolling is None:
        acis_rolling = load_acis_rolling_skill_ids()
    sid = row["skillId"]
    ar = row.get("activateRate")
    if sid in minus_one:
        if ar != -1:
            return f"skill {sid} must be activateRate -1 (pinned guaranteed registry)"
        if rolls_despite_minus_one_activate_rate(row, minus_one):
            gap = acis_land_metadata_gap(row, minus_one)
            if gap:
                return gap
            return _land_rate_level_gaps(
                row,
                ar,
                require_magic_level=False,
                validate_activate_rate=False,
            )
        return None
    if ar == -1:
        return f"skill {sid} activateRate -1 is not in debuff-land-rate-guaranteed.json"
    if sid in acis_rolling or uses_per_effect_land(row):
        gap = acis_land_metadata_gap(row, minus_one)
        if gap:
            return gap
        return _land_rate_level_gaps(row, ar, require_magic_level=False)
    if ar is None:
        return "missing activateRate"
    bp = (row.get("basicProperty") or "").strip()
    if not bp or bp.upper() == "NONE":
        return "missing basicProperty"
    level_gap = _land_rate_level_gaps(row, ar)
    if level_gap:
        return level_gap
    return None


def apply_magic_levels(merged: dict, ms: dict) -> None:
    levels = ms["levels"]
    ml_table = ms.get("magicLevel")
    ldata = merged.get("levelData") or []
    if not ml_table or not ldata:
        return
    for i in range(min(levels, len(ldata))):
        want = int(ml_table[i] if i < len(ml_table) else ml_table[-1])
        ldata[i]["magicLevel"] = want


def apply_land_meta_from_mobius(merged: dict, ms: dict, minus_one: set[int]) -> None:
    sid = merged["skillId"]
    rates = mobius_activate_rates(ms, sid)
    bp = mobius_basic_property(ms)
    guaranteed = sid in minus_one

    if guaranteed:
        merged["activateRate"] = -1
        if bp and bp != "NONE":
            merged["basicProperty"] = bp
        else:
            merged.pop("basicProperty", None)
    else:
        if rates is None:
            return
        if len(set(rates)) == 1:
            merged["activateRate"] = int(rates[0])
        else:
            merged["activateRate"] = [int(r) for r in rates]
        if bp and bp != "NONE":
            merged["basicProperty"] = bp
        elif "basicProperty" in merged and not bp:
            merged.pop("basicProperty", None)

    if ms.get("lvlBonusRate") is not None:
        merged["lvlBonusRate"] = int(ms["lvlBonusRate"])
    if ms.get("trait"):
        merged["trait"] = ms["trait"].strip().upper()

    apply_magic_levels(merged, ms)


def compute_patch(row: dict, ms: dict, minus_one: set[int]) -> dict | None:
    sid = row["skillId"]
    if ms.get("activateRateUnresolved"):
        raise SystemExit(
            f"skill {sid}: unresolved table ref {ms['activateRateUnresolved']!r} in activateRate "
            "(L2J_Mobius_CT_0_Interlude/dist/game/data/stats/skills/*.xml)"
        )
    if not row.get("isDebuff"):
        return None
    rates = mobius_activate_rates(ms, sid)
    if sid not in minus_one and rates is None:
        return None
    merged = json.loads(json.dumps(row))
    before = json.dumps(merged, sort_keys=True)
    apply_land_meta_from_mobius(merged, ms, minus_one)
    return merged if json.dumps(merged, sort_keys=True) != before else None


def land_meta_slice(skill: dict) -> dict:
    sid = skill["skillId"]
    out: dict = {"skillId": sid, "isDebuff": skill.get("isDebuff")}
    for key in LAND_META_KEYS:
        if key in skill:
            out[key] = skill[key]
    ml = [lv.get("magicLevel") for lv in skill.get("levelData") or []]
    if any(m is not None for m in ml):
        out["magicLevel"] = ml
    return out


def skill_object_diff(before: dict, after: dict) -> list[str]:
    changes: list[str] = []
    keys = set(before) | set(after)
    for key in sorted(keys):
        b, a = before.get(key), after.get(key)
        if b == a:
            continue
        if key == "levelData" and isinstance(b, list) and isinstance(a, list):
            for i, (bl, al) in enumerate(zip(b, a)):
                if bl == al:
                    continue
                lvl_keys = set(bl) | set(al)
                lvl_changed = [k for k in sorted(lvl_keys) if bl.get(k) != al.get(k)]
                if lvl_changed:
                    changes.append(f"levelData[{i + 1}].{','.join(lvl_changed)}")
            if len(b) != len(a):
                changes.append(f"levelData length {len(b)} -> {len(a)}")
            continue
        changes.append(key)
    return changes


def content_diff_report(baseline_path: Path, current: dict) -> dict:
    baseline = json.loads(baseline_path.read_text())
    base_by = {s["skillId"]: s for s in baseline["skills"]}
    cur_by = {s["skillId"]: s for s in current["skills"]}
    added = sorted(set(cur_by) - set(base_by))
    removed = sorted(set(base_by) - set(cur_by))
    changed = []
    for sid in sorted(set(base_by) & set(cur_by)):
        fields = skill_object_diff(base_by[sid], cur_by[sid])
        if fields:
            changed.append({"skillId": sid, "fields": fields})
    return {
        "baselineSkills": len(base_by),
        "currentSkills": len(cur_by),
        "addedSkills": added,
        "removedSkills": removed,
        "changedSkills": len(changed),
        "skills": changed,
    }


def check_minus_one_registry(mob: dict, minus_one: set[int], sources: dict[str, dict]) -> list[str]:
    problems: list[str] = []
    for sid in sorted(minus_one):
        ms = mob.get(sid)
        if not ms:
            problems.append(f"minus-one skill {sid} missing from Mobius XML")
            continue
        rates = ms.get("activateRate")
        bp = mobius_basic_property(ms)
        src = sources.get(str(sid), {})
        if mobius_has_positive_rate(rates) and bp and bp != "NONE":
            exc = src.get("allowPositiveRateWithBasicProperty")
            if not exc:
                problems.append(
                    f"skill {sid} is activateRate -1 but Mobius has rate {rates!r} and basicProperty {bp} "
                    f"(remove from minusOneSkillIds or document allowPositiveRateWithBasicProperty)"
                )
    return problems


def collect_debuff_patches(
    data: dict,
    mob: dict,
    minus_one: set[int],
    *,
    acis_rolling: set[int] | None = None,
) -> dict[int, dict]:
    if acis_rolling is None:
        acis_rolling = load_acis_rolling_skill_ids()
    updated: dict[int, dict] = {}
    for row in data["skills"]:
        if not row.get("isDebuff"):
            continue
        sid = row["skillId"]
        if sid in acis_rolling:
            continue
        ms = mob.get(sid)
        if not ms:
            continue
        patched = compute_patch(row, ms, minus_one)
        if patched is not None:
            updated[sid] = patched
    return updated


def detect_indent(raw: str) -> tuple[int, int]:
    if '"skills": [' in raw:
        return 2, 4
    return 2, 2


def run_self_test() -> int:
    """Mandatory review tests (must fail before fixes; run via --self-test)."""
    import os

    unresolved_dir = ROOT / "tests/Fineage.Game.Tests/Fixtures/mobius-skills-unresolved"
    script = Path(__file__)

    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        debuff_skills = tmp_path / "skills-debuff-unresolved.json"
        debuff_skills.write_text(
            json.dumps({
                "skills": [{
                    "skillId": 99001,
                    "name": "Unresolved Rate",
                    "isDebuff": True,
                    "levelData": [{"level": 1, "magicLevel": 1, "hitTimeMs": 0, "coolTimeMs": 0}],
                }],
            })
        )
        proc = subprocess.run(
            [sys.executable, str(script), str(unresolved_dir)],
            cwd=ROOT,
            capture_output=True,
            text=True,
            env={**os.environ, "FINEAGE_DEBUFF_LAND_TEST_SKILLS_JSON": str(debuff_skills)},
        )
        if proc.returncode == 0:
            print("FAIL: expected non-zero exit on unresolved activateRate debuff", file=sys.stderr)
            print(proc.stdout, proc.stderr, file=sys.stderr)
            return 1

    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        skills = tmp_path / "skills.json"
        guaranteed = tmp_path / "guaranteed.json"
        mob_dir = tmp_path / "mobius"
        mob_dir.mkdir()
        (mob_dir / "00900-00999.xml").write_text(
            """<list>
  <skill id="99010" levels="1" name="Bad Rate">
    <isDebuff>true</isDebuff>
    <activateRate>15</activateRate>
    <basicProperty>CON</basicProperty>
    <magicLevel>10</magicLevel>
    <levelData><level>1</level></levelData>
  </skill>
  <skill id="99011" levels="1" name="Bad ML">
    <isDebuff>true</isDebuff>
    <activateRate>80</activateRate>
    <basicProperty>WIT</basicProperty>
    <magicLevel>99</magicLevel>
  </skill>
  <skill id="99012" levels="1" name="Illegal minus one">
    <isDebuff>true</isDebuff>
    <activateRate>80</activateRate>
    <basicProperty>WIT</basicProperty>
    <magicLevel>20</magicLevel>
  </skill>
</list>"""
        )
        base_skill = {
            "skillId": 99010,
            "name": "Bad Rate",
            "isDebuff": True,
            "activateRate": 15,
            "basicProperty": "CON",
            "levelData": [{"level": 1, "magicLevel": 10, "hitTimeMs": 0, "coolTimeMs": 0}],
        }
        skills.write_text(json.dumps({"skills": [
            base_skill,
            {
                **base_skill,
                "skillId": 99011,
                "name": "Bad ML",
                "activateRate": 80,
                "basicProperty": "WIT",
                "levelData": [{"level": 1, "magicLevel": 5, "hitTimeMs": 0, "coolTimeMs": 0}],
            },
            {
                **base_skill,
                "skillId": 99012,
                "name": "Illegal minus one",
                "activateRate": -1,
                "levelData": [{"level": 1, "magicLevel": 20, "hitTimeMs": 0, "coolTimeMs": 0}],
            },
        ]}, indent=2))
        mob = mobius.parse_mobius_skills(mob_dir)
        data = json.loads(skills.read_text())
        minus_one = {99012}
        updated = collect_debuff_patches(data, mob, minus_one, acis_rolling=set())
        if not updated:
            print("FAIL: expected mobius drift for fixture skills", file=sys.stderr)
            return 1
        bad_minus_one_sources = {
            "99012": {"reason": "test", "mobiusFile": "x.xml", "mobiusLine": 1},
        }
        minus_problems = check_minus_one_registry(mob, minus_one, bad_minus_one_sources)
        if not minus_problems:
            print("FAIL: expected minus-one registry violation for rate+basicProperty", file=sys.stderr)
            return 1

    print("OK: self-test (unresolved exit + mobius drift detection)")
    return 0


def main() -> int:
    import os

    if "--self-test" in sys.argv[1:]:
        return run_self_test()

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
    minus_one, sources = load_guaranteed_registry()
    acis_rolling = load_acis_rolling_skill_ids()
    mob = mobius.parse_mobius_skills(src)

    skills_path = Path(os.environ.get("FINEAGE_DEBUFF_LAND_TEST_SKILLS_JSON", SKILLS_JSON))
    raw = skills_path.read_text()
    data = json.loads(raw)
    indent, obj_indent = detect_indent(raw)

    debuff_missing_mobius: list[int] = []
    for row in data["skills"]:
        if not row.get("isDebuff"):
            continue
        sid = row["skillId"]
        ms = mob.get(sid)
        if not ms:
            debuff_missing_mobius.append(sid)
            continue
        if ms.get("activateRateUnresolved"):
            print(
                f"skill {sid}: unresolved Mobius activateRate {ms['activateRateUnresolved']!r}",
                file=sys.stderr,
            )
            return 1

    updated = collect_debuff_patches(data, mob, minus_one, acis_rolling=acis_rolling)

    if content_report:
        after_raw = raw if not updated else mobius.replace_skill_objects(raw, updated, indent, obj_indent)
        rep = content_diff_report(content_report, json.loads(after_raw))
        print(json.dumps(rep, indent=2))
        return 0

    if check_only:
        problems: list[str] = []
        if debuff_missing_mobius:
            problems.extend(f"debuff skill {sid} missing from Mobius XML" for sid in debuff_missing_mobius)
        problems.extend(check_minus_one_registry(mob, minus_one, sources))
        problems.extend(check_acis_effect_zone_debuff_registry(acis_rolling))
        if updated:
            for sid in sorted(updated)[:40]:
                b = land_meta_slice(next(r for r in data["skills"] if r["skillId"] == sid))
                a = land_meta_slice(updated[sid])
                problems.append(f"skill {sid} drift stored={b} expected={a}")
            if len(updated) > 40:
                problems.append(f"... and {len(updated) - 40} more patched skills")
        gaps = []
        for row in data["skills"]:
            reason = land_rate_gap(row, minus_one, acis_rolling)
            if reason:
                gaps.append({"skillId": row["skillId"], "name": row.get("name"), "reason": reason})
        for p in problems:
            print(p, file=sys.stderr)
        if gaps:
            print(json.dumps({"gaps": gaps}, indent=2))
        if problems or gaps:
            print(
                f"FAIL: mobius_drift={len(updated)} gaps={len(gaps)} missing_mobius={len(debuff_missing_mobius)}",
                file=sys.stderr,
            )
            return 1
        print(
            f"OK: debuff land-rate metadata matches Mobius "
            f"({len(minus_one)} pinned -1, {len(acis_rolling)} aCis rolling)"
        )
        return 0

    if verify_idempotent:
        simulated = json.loads(
            mobius.replace_skill_objects(raw, updated, indent, obj_indent) if updated else raw
        )
        second = collect_debuff_patches(simulated, mob, minus_one, acis_rolling=acis_rolling)
        if second:
            print(f"FAIL: idempotent re-run would change {len(second)} skill(s): {sorted(second)}", file=sys.stderr)
            return 1
        print("OK: idempotent re-run produces zero further patches")
        return 0

    if updated:
        raw = mobius.replace_skill_objects(raw, updated, indent, obj_indent)
        data = json.loads(raw)
        SKILLS_JSON.write_text(raw)

    gaps = []
    for row in data["skills"]:
        reason = land_rate_gap(row, minus_one, acis_rolling)
        if reason:
            gaps.append({"skillId": row["skillId"], "name": row.get("name"), "reason": reason})

    report = {"patched": sorted(updated.keys()), "gaps": gaps, "minusOneRegistry": sorted(minus_one)}
    print(json.dumps(report, indent=2))
    if gaps:
        print(f"WARN: {len(gaps)} debuff(s) still missing metadata", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
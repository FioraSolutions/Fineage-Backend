#!/usr/bin/env python3
"""Wholesale aCis Interlude C6 NPC template overlay for data/npcs.json (Refs #1535).

Pinned source: ref/acis-382-stable/data/xml/npcs/*.xml (see ref/acis-interlude-c6-pin.json).

After tools/regen_npcs.py Mobius passes (AI skills, lethalable, race, weapons, …), this script
overwrites aCis-owned combat/identity fields for every eligible NPC. Excluded IDs keep the
whole committed row untouched.

Usage:
  sync_npc_templates_from_acis.py [--check] [--diff-report PATH]
"""
from __future__ import annotations

import hashlib
import json
import math
import os
import sys
from pathlib import Path

import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
NPCS_JSON = Path(
    os.environ.get("FINEAGE_NPCS_JSON", str(ROOT / "data" / "npcs.json"))
)
ACIS_NPC_DIR = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "npcs"
PIN_JSON = ROOT / "ref" / "acis-interlude-c6-pin.json"
MANIFEST = ACIS_NPC_DIR / "SHA256SUMS.txt"

# aCis CreatureTemplate.java defaults when <set> is absent
ACIS_ATTR_DEFAULTS: dict[str, int] = {
    "str": 40,
    "con": 21,
    "dex": 30,
    "int": 20,
    "wit": 43,
    "men": 20,
}

# Fineage NpcCatalog.json omission defaults (only non-default attrs are written)
JSON_ATTR_DEFAULTS: dict[str, int] = {
    "str": 40,
    "con": 43,
    "int": 21,
    "wit": 20,
    "men": 10,
}

# Mobius import_npc_templates.CUSTOM_NPC_IDS — not in retail aCis XML
CUSTOM_NPC_IDS: frozenset[int] = frozenset({50007})

# Fineage rows with no aCis XML row (keep whole old row)
NOT_IN_ACIS_IDS: frozenset[int] = frozenset(
    {
        25517,
        25518,
        25519,
        27201,
        27202,
        27203,
        27204,
        27205,
        27206,
        27207,
        27208,
        27209,
        27210,
        27211,
        27212,
        27213,
        29059,
        29077,
        29078,
        29079,
        29080,
        29081,
        29082,
        29083,
        29084,
        29085,
        29086,
        29087,
        29088,
        29089,
        29090,
        29091,
        29092,
        29093,
        29094,
        31390,
        31391,
        31392,
        31393,
        31394,
        31395,
        31396,
        31397,
        31398,
        31399,
        31400,
        31401,
        32108,
        32129,
    }
)

# EffectPoint signets — Mobius-tuned; keep whole row (not aCis wholesale)
EFFECT_POINT_IDS: frozenset[int] = frozenset(
    {
        13018,
        13019,
        13020,
        13021,
        13022,
        13023,
        13024,
        13025,
        13026,
        13027,
        13028,
        13029,
        13030,
    }
)

EXCLUDED_IDS: frozenset[int] = NOT_IN_ACIS_IDS | EFFECT_POINT_IDS | CUSTOM_NPC_IDS

# aCis NpcTemplate: only combatant-like types are attackable (service NPCs are not).
ACIS_ATTACKABLE_TYPES = frozenset(
    {
        "Monster",
        "RaidBoss",
        "GrandBoss",
        "FestivalMonster",
        "PenaltyMonster",
        "RiftInvader",
        "Chest",
        "HalishaChest",
        "SiegeGuard",
        "FeedableBeast",
        "FriendlyMonster",
        "GoldenRamMercenary",
        "SiegeNpc",
        "SiegeSummon",
    }
)

# Fields transcribed from aCis XML (Mobius-only fields such as accuracy stay on the row)
# Approved for wholesale aCis import in #1535 — NOT name/title/type (Mobius instance routing).
ACIS_OWNED_FIELDS = frozenset(
    {
        "level",
        "collisionRadius",
        "collisionHeight",
        "hp",
        "mp",
        "hpRegen",
        "mpRegen",
        "pAtk",
        "pDef",
        "mAtk",
        "mDef",
        "critical",
        "attackSpeed",
        "runSpeed",
        "walkSpeed",
        "exp",
        "sp",
        "str",
        "con",
        "int",
        "wit",
        "men",
        "dex",
        "aggroRange",
        "clanHelpRange",
        "clans",
    }
)

PIPELINE_OWNED = frozenset(
    {
        "aiSkills",
        "defenceTraits",
        "lethalable",
        "race",
        "attackType",
        "rhand",
        "lhand",
        "soulShot",
        "soulShotChance",
        "spiritShot",
        "spiritShotChance",
        "ssCount",
        "spsCount",
        "minSkillChance",
        "maxSkillChance",
        "despawnTimeSeconds",
        "skillDelaySeconds",
        "ignoreNpcIds",
        "randomAnimation",
        "accuracy",
        "evasion",
        "attackRange",
        "randomDamage",
        "shieldDef",
        "shieldRate",
    }
)


def verify_manifest() -> None:
    if not MANIFEST.is_file():
        raise SystemExit(f"missing {MANIFEST}")
    for line in MANIFEST.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if not line:
            continue
        digest, name = line.split(None, 1)
        path = ACIS_NPC_DIR / name
        if not path.is_file():
            raise SystemExit(f"manifest lists missing file {path}")
        got = hashlib.sha256(path.read_bytes()).hexdigest()
        if got != digest:
            raise SystemExit(f"SHA-256 mismatch for {name}: want {digest}, got {got}")


def parse_ai(node: ET.Element | None) -> dict:
    out: dict = {"aggroRange": 0, "clanHelpRange": 0, "clans": []}
    if node is None:
        return out
    if "aggro" in node.attrib:
        out["aggroRange"] = int(float(node.attrib["aggro"]))
    if "clanRange" in node.attrib:
        out["clanHelpRange"] = int(float(node.attrib["clanRange"]))
    clan = node.attrib.get("clan")
    if clan:
        out["clans"] = [c.strip() for c in clan.split(";") if c.strip()]
    return out


def parse_acis_npc(node: ET.Element) -> dict:
    sets = {s.attrib["name"]: s.attrib["val"] for s in node.findall("set")}
    ai = parse_ai(node.find("ai"))

    def f(name: str, default: float = 0.0) -> float:
        if name not in sets:
            return default
        return float(sets[name])

    def i(name: str, default: int | None = None) -> int:
        if name not in sets:
            if default is None:
                raise KeyError(name)
            return default
        return int(round(float(sets[name])))

    npc_type = sets.get("type", "Folk").strip() or "Folk"
    aggro = ai["aggroRange"]
    # Retail monsters with aggro 0 are not proactive; others follow aCis aggro.
    aggressive = aggro > 0 and npc_type in ("Monster", "RaidBoss", "GrandBoss")

    row: dict = {
        "name": (node.attrib.get("name") or "").strip(),
        "title": (node.attrib.get("title") or "").strip(),
        "type": npc_type,
        "level": i("level", 1),
        "collisionRadius": max(0.1, f("radius", 0.1)),
        "collisionHeight": max(0.1, f("height", 0.1)),
        "attackable": npc_type in ACIS_ATTACKABLE_TYPES,
        "aggressive": aggressive,
        "hp": f("hp", 1.0),
        "mp": f("mp", 1.0),
        "hpRegen": f("hpRegen"),
        "mpRegen": f("mpRegen"),
        "runSpeed": max(0.1, f("runSpd", 0.1)),
        "walkSpeed": max(0.1, f("walkSpd", 0.1)),
        "exp": int(f("exp")),
        "sp": int(f("sp")),
        "pAtk": f("pAtk"),
        "pDef": f("pDef"),
        "attackSpeed": i("atkSpd", 0),
        "mAtk": f("mAtk"),
        "mDef": f("mDef"),
        "critical": i("crit", 0),
        "dex": i("dex", ACIS_ATTR_DEFAULTS["dex"]),
        "str": i("str", ACIS_ATTR_DEFAULTS["str"]),
        "con": i("con", ACIS_ATTR_DEFAULTS["con"]),
        "int": i("int", ACIS_ATTR_DEFAULTS["int"]),
        "wit": i("wit", ACIS_ATTR_DEFAULTS["wit"]),
        "men": i("men", ACIS_ATTR_DEFAULTS["men"]),
        "aggroRange": aggro,
        "clanHelpRange": ai["clanHelpRange"],
    }
    if ai["clans"]:
        row["clans"] = ai["clans"]
    return row


def load_acis_templates() -> dict[int, dict]:
    verify_manifest()
    by_id: dict[int, dict] = {}
    for path in sorted(ACIS_NPC_DIR.glob("*.xml")):
        if path.name == "SHA256SUMS.txt":
            continue
        root = ET.parse(path).getroot()
        for node in root.findall("npc"):
            npc_id = int(node.attrib["id"])
            if npc_id in by_id:
                raise SystemExit(f"duplicate aCis npc id {npc_id} in {path.name}")
            by_id[npc_id] = parse_acis_npc(node)
    return by_id


def emit_optional_attrs(row: dict) -> dict:
    """Drop str/con/int/wit/men when they equal Fineage catalog defaults; dex always emitted."""
    out = dict(row)
    for key, default in JSON_ATTR_DEFAULTS.items():
        if key in out and int(out[key]) == default:
            out.pop(key, None)
    if int(out.get("dex", 30)) <= 0:
        out["dex"] = 30
    return out


def apply_acis_aggressive_flag(merged: dict) -> None:
    """aCis NpcTemplate: aggro 0 is not proactive; use Mobius instance type (unchanged by overlay)."""
    aggro = int(merged.get("aggroRange") or 0)
    npc_type = merged.get("type") or "Folk"
    merged["aggressive"] = aggro > 0 and npc_type in ("Monster", "RaidBoss", "GrandBoss")


def merge_row(old: dict, acis: dict) -> dict:
    merged = dict(old)
    for key in ACIS_OWNED_FIELDS:
        if key in acis:
            merged[key] = acis[key]
    if "aggroRange" in acis:
        apply_acis_aggressive_flag(merged)
    return emit_optional_attrs(merged)


def eligible(npc_id: int) -> bool:
    return npc_id not in EXCLUDED_IDS


def apply(acis: dict[int, dict], rows: list[dict]) -> tuple[list[dict], list[dict]]:
    by_id = {r["npcId"]: r for r in rows}
    changes: list[dict] = []
    for npc_id in sorted(by_id):
        if not eligible(npc_id):
            if npc_id not in acis and npc_id not in NOT_IN_ACIS_IDS and npc_id not in CUSTOM_NPC_IDS:
                if npc_id in EFFECT_POINT_IDS:
                    continue
                # custom/event ids excluded above
                continue
            continue
        if npc_id not in acis:
            raise SystemExit(
                f"npc {npc_id} is not in pinned aCis XML and not in the exclusion list "
                f"(add to NOT_IN_ACIS_IDS or CUSTOM_NPC_IDS)"
            )
        before = by_id[npc_id]
        after = merge_row(before, acis[npc_id])
        if before != after:
            changes.append(
                {
                    "npcId": npc_id,
                    "name": after.get("name"),
                    "type": after.get("type"),
                    "before": {k: before.get(k) for k in ACIS_OWNED_FIELDS if before.get(k) != after.get(k)},
                    "after": {k: after.get(k) for k in ACIS_OWNED_FIELDS if before.get(k) != after.get(k)},
                }
            )
        by_id[npc_id] = after
    return [by_id[i] for i in sorted(by_id)], changes


def compare_transcription(rows: list[dict], acis: dict[int, dict]) -> list[str]:
    problems: list[str] = []
    by_id = {r["npcId"]: r for r in rows}
    for npc_id, row in by_id.items():
        if not eligible(npc_id):
            continue
        if npc_id not in acis:
            problems.append(f"npc {npc_id}: eligible but missing from pinned aCis XML")
            continue
        merged = merge_row(row, acis[npc_id])
        for key in sorted(ACIS_OWNED_FIELDS):
            ev, gv = row.get(key, "<absent>"), merged.get(key, "<absent>")
            if isinstance(ev, list):
                if ev != gv:
                    problems.append(f"npc {npc_id}: {key} {ev!r} != {gv!r}")
            elif isinstance(ev, (int, float)) and isinstance(gv, (int, float)):
                if abs(float(ev) - float(gv)) > 0.0005:
                    problems.append(f"npc {npc_id}: {key} {ev!r} != {gv!r}")
            elif ev != gv:
                problems.append(f"npc {npc_id}: {key} {ev!r} != {gv!r}")
    return problems


def write_npcs_catalog(data: dict) -> None:
    """Match tools/import_npc_templates.write_templates formatting for CI byte-stable regen."""
    lines = [
        "{",
        '  "source": ' + json.dumps(data["source"]) + ",",
        '  "npcs": [',
    ]
    npcs = data["npcs"]
    for index, row in enumerate(npcs):
        comma = "," if index + 1 < len(npcs) else ""
        lines.append(
            "    "
            + json.dumps(row, ensure_ascii=False, separators=(", ", ": "), sort_keys=True)
            + comma
        )
    lines.append("  ]")
    lines.append("}")
    NPCS_JSON.write_text("\n".join(lines) + "\n", encoding="utf-8")


def main() -> int:
    check = "--check" in sys.argv
    diff_report = None
    for i, arg in enumerate(sys.argv):
        if arg == "--diff-report" and i + 1 < len(sys.argv):
            diff_report = Path(sys.argv[i + 1])

    acis = load_acis_templates()
    data = json.loads(NPCS_JSON.read_text(encoding="utf-8"))
    rows = data["npcs"]
    merged, changes = apply(acis, rows)

    if diff_report:
        diff_report.write_text(json.dumps(changes, indent=2), encoding="utf-8")

    if check:
        problems = compare_transcription(merged, acis)
        if problems:
            print("\n".join(problems[:50]), file=sys.stderr)
            if len(problems) > 50:
                print(f"... and {len(problems) - 50} more", file=sys.stderr)
            raise SystemExit(f"aCis NPC overlay drift: {len(problems)} field(s)")
        on_disk = {r["npcId"]: r for r in rows}
        file_problems: list[str] = []
        for npc_id in sorted(i for i in on_disk if eligible(i)):
            if merge_row(on_disk[npc_id], acis[npc_id]) != on_disk[npc_id]:
                file_problems.append(f"npc {npc_id}: data/npcs.json not overlaid with aCis")
        if file_problems:
            print("\n".join(file_problems[:30]), file=sys.stderr)
            raise SystemExit(f"committed npcs.json not synced: {len(file_problems)} row(s)")
        print(f"OK: {len(acis)} aCis templates, {len(changes)} changed rows, exclusions={len(EXCLUDED_IDS)}")
        return 0

    data["npcs"] = merged
    data["source"] = (
        "Mobius CT0 Interlude pipeline (tools/regen_npcs.py) with aCis Interlude C6 wholesale stats "
        f"(ref/acis-382-stable/data/xml/npcs, {len(acis)} templates)"
    )
    write_npcs_catalog(data)
    print(f"wrote {NPCS_JSON} ({len(changes)} rows updated from aCis)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
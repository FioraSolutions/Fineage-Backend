#!/usr/bin/env python3
"""Per-field diff counts and examples: Mobius pipeline row vs aCis-owned overlay (Refs #1535)."""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
from sync_npc_templates_from_acis import ACIS_OWNED_FIELDS, apply, eligible, load_acis_templates

MOBIUS_DEFAULT = Path("/tmp/mobius-ci/L2J_Mobius_CT_0_Interlude")


def mobius_only_npcs(mobius: Path, npcs_out: Path) -> list[dict]:
    env = os.environ.copy()
    env["FINEAGE_NPCS_JSON"] = str(npcs_out)
    data = mobius / "dist" / "game" / "data"
    npcs_xml = data / "stats" / "npcs"
    committed = ROOT / "data" / "npcs.json"
    backup = committed.read_bytes() if committed.is_file() else None
    try:
        subprocess.run(
            [sys.executable, str(ROOT / "tools" / "import_npc_templates.py"), str(mobius), "--templates-only"],
            cwd=ROOT,
            env=env,
            check=True,
        )
        shutil.copy(npcs_out, committed)
        for script, args in [
            ("scripts/gen_npc_races.py", [str(npcs_xml)]),
            ("scripts/gen_npc_weapons.py", [str(npcs_xml), str(committed)]),
            ("scripts/gen_npc_shots.py", [str(npcs_xml)]),
            ("scripts/gen_npc_beast_shot_counts.py", [str(npcs_xml)]),
            ("scripts/gen_npc_ai_skills.py", [str(data)]),
            ("scripts/gen_npc_weapon_traits.py", [str(data)]),
            ("scripts/gen_npc_lethalable.py", [str(data)]),
        ]:
            subprocess.run([sys.executable, str(ROOT / script), *args], cwd=ROOT, check=True)
        shutil.copy(committed, npcs_out)
        return json.loads(npcs_out.read_text(encoding="utf-8"))["npcs"]
    finally:
        if backup is not None:
            committed.write_bytes(backup)


def main() -> int:
    mobius = Path(sys.argv[1]) if len(sys.argv) > 1 else MOBIUS_DEFAULT
    out_json = Path(sys.argv[2]) if len(sys.argv) > 2 else ROOT / "data" / "acis-npc-import-field-breakdown.json"

    acis = load_acis_templates()
    tmp = ROOT / "local-logs" / "mobius-only-npcs.json"
    tmp.parent.mkdir(parents=True, exist_ok=True)
    mobius_rows = mobius_only_npcs(mobius, tmp)
    _, changes = apply(acis, mobius_rows)

    per_field: dict[str, int] = defaultdict(int)
    examples: dict[str, list[dict]] = defaultdict(list)

    for ch in changes:
        npc_id = ch["npcId"]
        for field in ACIS_OWNED_FIELDS:
            if field not in ch.get("before", {}) and field not in ch.get("after", {}):
                continue
            before = ch["before"].get(field)
            after = ch["after"].get(field)
            if before == after:
                continue
            per_field[field] += 1
            if len(examples[field]) < 5:
                examples[field].append(
                    {
                        "npcId": npc_id,
                        "name": acis.get(npc_id, {}).get("name"),
                        "mobius": before,
                        "acis": after,
                        "acisXml": ch.get("name"),
                    }
                )

    total_rows = len(changes)
    payload = {
        "changedNpcRows": total_rows,
        "perFieldCount": dict(sorted(per_field.items(), key=lambda kv: (-kv[1], kv[0]))),
        "examplesPerField": dict(examples),
        "ownedFields": sorted(ACIS_OWNED_FIELDS),
    }
    out_json.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {out_json} ({total_rows} rows, {sum(per_field.values())} field deltas)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
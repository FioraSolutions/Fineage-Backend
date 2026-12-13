#!/usr/bin/env python3
"""Patch data/npcs.json with Mobius <c>setLethalable(false)</c> spawns.

Mobius clears <c>Creature.isLethalable</c> (default true, <c>Creature.java:247</c>) in two places:

  * raid / grand bosses in their own classes (<c>RaidBoss.java:50</c>, <c>GrandBoss.java:46</c>) -> the zone reads
    that from the template <c>type</c>, no NPC row needs a flag;
  * <c>Door</c> (<c>Door.java:82</c>) -> Fineage's doors are NpcType "Door" with NpcId 0, handled by the same type rule;
  * an AI script: <c>dist/game/data/scripts/ai/others/NonLethalableNpcs.java:28-37</c> listens on spawn ids and calls
    <c>setLethalable(false)</c> in <c>onSpawn</c>.

This pass is the third source: it reads every AI script under <c>scripts/ai</c>, resolves the ids a class registers with
<c>addSpawnId(..)</c> (inline arrays, <c>new int[] {..}</c> and named <c>int[]</c> constants), and writes
<code>lethalable: false</code> onto those npcs.json rows. A spawn id the AI names but the template tree does not contain
is refused with the id and the script path instead of being dropped silently.

Usage:
  python3 scripts/gen_npc_lethalable.py <mobius dist/game/data> [--check]
  --check  regenerate in memory and exit 1 if data/npcs.json differs (CI)
"""

from __future__ import annotations

import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
NPCS = ROOT / "data" / "npcs.json"
KEY = "lethalable"

# addSpawnId(TEXT) where TEXT is an identifier, a literal array, or new int[] {..}.
ADD_SPAWN = re.compile(r"addSpawnId\s*\(([^;]*?)\)\s*;", re.S)
ARRAY_CONST = re.compile(r"\bint\s*\[\s*\]\s*(\w+)\s*=\s*\{([^}]*)\}", re.S)
SET_LETHAL_FALSE = re.compile(r"setLethalable\s*\(\s*false\s*\)")
ON_SPAWN = re.compile(r"\bonSpawn\s*\([^)]*\)\s*\{")


def strip_comments(text: str) -> str:
    """Drop // and /* */ comments so ids inside documentation are not misread as code."""
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return re.sub(r"//[^\n]*", "", text)


def ints(text: str) -> list[int]:
    return [int(v) for v in re.findall(r"\d+", text)]


def spawn_ids(java: str, path: pathlib.Path) -> list[int]:
    """Ids a script registers through addSpawnId, whether inline or via an int[] constant."""
    arrays = {name: ints(body) for name, body in ARRAY_CONST.findall(java)}
    ids: list[int] = []
    for arg in ADD_SPAWN.findall(java):
        arg = arg.strip()
        if arg.startswith("new"):
            ids.extend(ints(arg))
            continue
        literal = re.fullmatch(r"\{([^}]*)\}", arg, re.S)
        if literal:
            ids.extend(ints(literal.group(1)))
            continue
        if arg.isidentifier():
            if arg not in arrays:
                raise SystemExit(f"{path}: addSpawnId({arg}) names an int[] this pass cannot resolve; extend it")
            ids.extend(arrays[arg])
            continue
        # Anything else (a field access on another class, a call) cannot be transcribed from this file alone.
        raise SystemExit(f"{path}: addSpawnId({arg}) is not a literal ids list; extend gen_npc_lethalable.py")
    return ids


def lethalable_ids(ai_dir: pathlib.Path) -> dict[int, pathlib.Path]:
    """npc id -> the script that clears its lethalable flag (first script wins, deterministic by path)."""
    out: dict[int, pathlib.Path] = {}
    for path in sorted(ai_dir.rglob("*.java")):
        raw = path.read_text(encoding="utf-8", errors="replace")
        if "setLethalable(false)" not in raw:
            continue
        java = strip_comments(raw)
        if not SET_LETHAL_FALSE.search(java):
            continue
        # onSpawn is where Mobius sets the flag; an id registered for another callback would be a wrong transcription.
        if not ON_SPAWN.search(java):
            raise SystemExit(f"{path}: setLethalable(false) is not inside onSpawn; extend gen_npc_lethalable.py")
        for npc_id in spawn_ids(java, path):
            out.setdefault(npc_id, path)
    return out


def main() -> int:
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    flags = {a for a in sys.argv[1:] if a.startswith("--")}
    if len(args) != 1 or flags - {"--check"}:
        raise SystemExit(__doc__)
    data = pathlib.Path(args[0]).resolve()
    ai_dir = data / "scripts" / "ai"
    if not ai_dir.is_dir():
        raise SystemExit(f"no scripts/ai under {data}; pass the Mobius dist/game/data directory")
    wanted = lethalable_ids(ai_dir)

    doc = json.loads(NPCS.read_text(encoding="utf-8"))
    by_id = {int(row["npcId"]): row for row in doc["npcs"]}
    unknown = sorted(set(wanted) - set(by_id))
    if unknown:
        detail = ", ".join(f"{npc_id} ({wanted[npc_id].relative_to(data).as_posix()})" for npc_id in unknown)
        raise SystemExit(f"{NPCS.name}: non-lethalable spawn ids missing from the template tree: {detail}")

    rows = sorted(set(wanted))
    for row in doc["npcs"]:
        row.pop(KEY, None)
    for npc_id in rows:
        by_id[npc_id][KEY] = False

    if "--check" in flags:
        before = json.loads(NPCS.read_text(encoding="utf-8"))
        if before["npcs"] == doc["npcs"]:
            print(f"{NPCS.name} lethalable: {" ".join(str(n) for n in rows)}")
            return 0
        drifted = [
            row["npcId"]
            for row, old in zip(doc["npcs"], before["npcs"])
            if row.get(KEY) != old.get(KEY)
        ]
        print(f"DRIFT {NPCS.name} lethalable: {drifted}")
        return 1

    lines = ["{", f'  "source": {json.dumps(doc.get("source", ""))},', '  "npcs": [']
    for index, row in enumerate(doc["npcs"]):
        comma = "," if index + 1 < len(doc["npcs"]) else ""
        lines.append("    " + json.dumps(row, ensure_ascii=False, separators=(", ", ": ")) + comma)
    lines.append("  ]")
    lines.append("}")
    NPCS.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"{NPCS.name}: lethalable=false on {len(rows)} npcs ({", ".join(str(n) for n in rows)})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

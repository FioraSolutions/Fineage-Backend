#!/usr/bin/env python3
"""Write the lethalable flag onto every data/npcs.json row from Mobius.

Mobius keeps a per-creature flag, <c>Creature._lethalable = true</c> (<c>Creature.java:247</c>), read by
<c>Lethal</c> (<c>Lethal.java:65-68</c>) and cleared in exactly four places:

  * <c>RaidBoss.java:50</c> and <c>GrandBoss.java:46</c> -> Fineage reads that from the template <c>type</c>;
  * <c>Door.java:82</c> -> Fineage's doors are NpcType "Door", read from the template <c>type</c>;
  * an AI script: <c>dist/game/data/scripts/ai/others/NonLethalableNpcs.java:47</c> calls
    <c>setLethalable(false)</c> for the spawn ids it registers with <c>addSpawnId(..)</c>.

This pass resolves the AI-script ids and writes <c>lethalable</c> onto EVERY row: <c>false</c> for a spawn id a
script clears, <c>true</c> for everything else. The flag is deliberately not left implicit: a row without it is a
broken transcription, so <c>NpcCatalog</c> refuses to load such a row instead of silently treating it as lethalable.

A spawn id the AI names but the template tree does not contain is refused with the id and the script path instead of
being dropped silently.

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


def method_body(text: str, header: re.Pattern[str]) -> str | None:
    """The balanced-brace body of the first method `header` matches, or None."""
    m = header.search(text)
    if not m:
        return None
    depth = 0
    for index in range(m.end() - 1, len(text)):
        char = text[index]
        if char == "{":
            depth += 1
        elif char == "}":
            depth -= 1
            if depth == 0:
                return text[m.end() : index]
    return None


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
        # The clearing must sit inside onSpawn, the callback Mobius clears the flag in: the same call in another
        # callback (or only in a comment, filtered above) would be the wrong transcription.
        body = method_body(java, ON_SPAWN)
        if body is None:
            raise SystemExit(f"{path}: setLethalable(false) has no onSpawn method; extend gen_npc_lethalable.py")
        if not SET_LETHAL_FALSE.search(body):
            raise SystemExit(
                f"{path}: setLethalable(false) is not inside onSpawn (it is in another method); "
                "extend gen_npc_lethalable.py"
            )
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

    # Every row carries the flag: false only for the ids the AI scripts clear, true for the Mobius class default.
    # The key is appended (popped first) so it lands where the other generator passes leave it: the file stays
    # byte-identical when the pipeline reruns, which the npc-data-check workflow verifies.
    for row in doc["npcs"]:
        row.pop(KEY, None)
        row[KEY] = int(row["npcId"]) not in wanted

    if "--check" in flags:
        before = json.loads(NPCS.read_text(encoding="utf-8"))
        drifted = [
            row["npcId"]
            for row, old in zip(doc["npcs"], before["npcs"])
            if row.get(KEY) is not old.get(KEY)
        ]
        if not drifted:
            print(f"{NPCS.name} lethalable: explicit on {len(doc['npcs'])} rows, false on {len(wanted)}")
            return 0
        print(f"DRIFT {NPCS.name} lethalable: {drifted}")
        return 1

    lines = ["{", f'  "source": {json.dumps(doc.get("source", ""))},', '  "npcs": [']
    for index, row in enumerate(doc["npcs"]):
        comma = "," if index + 1 < len(doc["npcs"]) else ""
        lines.append("    " + json.dumps(row, ensure_ascii=False, separators=(", ", ": ")) + comma)
    lines.append("  ]")
    lines.append("}")
    NPCS.write_text("\n".join(lines) + "\n", encoding="utf-8")
    false_rows = ", ".join(str(n) for n in sorted(wanted))
    print(f"{NPCS.name}: lethalable written on {len(doc['npcs'])} npcs, false on {false_rows}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

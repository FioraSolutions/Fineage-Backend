#!/usr/bin/env python3
"""Write Russian HTML for 3rd-class saga quests Q078–Q085."""
from __future__ import annotations

import re
import sys
from pathlib import Path

QUEST_FOLDERS = [
    "00078_saga_of_the_doomcryer",
    "00079_saga_of_the_adventurer",
    "00080_saga_of_the_wind_rider",
    "00081_saga_of_the_ghost_hunter",
    "00082_saga_of_the_sagittarius",
    "00083_saga_of_the_moonlight_sentinel",
    "00084_saga_of_the_ghost_sentinel",
    "00085_saga_of_the_cardinal",
]

FRAGMENT_FILES = [
    "00078.py",
    "00079.py",
    "00080.py",
    "00081.py",
    "00082.py",
    "00083.py",
    "00084.py",
    "00085.py",
]

RU_BY_REL: dict[str, str] = {}


def _populate() -> None:
    def p(folder: str, name: str, body: str) -> None:
        RU_BY_REL[f"{folder}/{name}"] = body

    frag_dir = Path(__file__).resolve().parent / "_saga_q078_q085_ru_fragments"
    for frag_name in FRAGMENT_FILES:
        frag_path = frag_dir / frag_name
        if not frag_path.is_file():
            raise FileNotFoundError(f"missing translation fragment {frag_path}")
        ns: dict[str, object] = {"p": p}
        exec(frag_path.read_text(encoding="utf-8"), ns)  # noqa: S102


_populate()

ACTION_RE = re.compile(r'action="([^"]*)"')
PLACEHOLDER_RE = re.compile(r'%[^%]+%')


def bypass_actions(html: str) -> list[str]:
    return ACTION_RE.findall(html)


def placeholders(html: str) -> list[str]:
    return PLACEHOLDER_RE.findall(html)


def repo_root() -> Path:
    return Path(__file__).resolve().parents[1]


def main() -> int:
    root = repo_root()
    en_root = root / "data/quests"
    ru_root = root / "data/l10n/ru/html/quests"
    failures: list[str] = []
    written = 0

    for folder in QUEST_FOLDERS:
        en_dir = en_root / folder
        if not en_dir.is_dir():
            failures.append(f"missing en folder {folder}")
            continue
        for en_path in sorted(en_dir.glob("*.htm")):
            rel = f"{folder}/{en_path.name}"
            ru_body = RU_BY_REL.get(rel)
            if ru_body is None:
                failures.append(f"missing translation for {rel}")
                continue
            en_body = en_path.read_text(encoding="utf-8")
            if bypass_actions(en_body) != bypass_actions(ru_body):
                failures.append(f"bypass mismatch {rel}")
            if placeholders(en_body) != placeholders(ru_body):
                failures.append(f"placeholder mismatch {rel}")
            out = ru_root / folder / en_path.name
            out.parent.mkdir(parents=True, exist_ok=True)
            if not out.exists() or out.read_text(encoding="utf-8") != ru_body:
                out.write_text(ru_body, encoding="utf-8")
                written += 1

    expected = sum(len(list((en_root / f).glob("*.htm"))) for f in QUEST_FOLDERS if (en_root / f).is_dir())
    if len(RU_BY_REL) != expected:
        failures.append(f"translation map size {len(RU_BY_REL)} != en file count {expected}")

    print(f"Wrote/updated {written} files under data/l10n/ru/html/quests")
    if failures:
        for line in failures:
            print(line, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
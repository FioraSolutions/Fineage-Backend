#!/usr/bin/env python3
"""Generate Russian HTML for Elf / Dark Elf / Orc / Dwarf starter villages."""
from __future__ import annotations

import sys
from pathlib import Path

from four_race_starter_ru_translations import RU_BY_EN_SHA1


def repo_root() -> Path:
    return Path(__file__).resolve().parents[1]


def sha1(text: str) -> str:
    import hashlib

    return hashlib.sha1(text.encode("utf-8")).hexdigest()


def list_missing(root: Path) -> list[Path]:
    miss: list[Path] = []
    ru_root = root / "data/l10n/ru/html"
    en_q = root / "data/quests/00999_t0_tutorial"
    ru_q = ru_root / "quests/00999_t0_tutorial"
    for p in sorted(en_q.glob("*.htm")):
        if p.name.startswith(("30370", "30400", "30129", "30131", "30573", "30575", "30528", "30530")):
            if not (ru_q / p.name).exists():
                miss.append(p)
    en_d = root / "data/html/default"
    ru_d = ru_root / "default"
    for pid in [30370, 30400, 30131, 30575, 30530, 30599, 30600, 30601, 30602]:
        for p in sorted(en_d.glob(f"{pid}*.htm")):
            if not (ru_d / p.name).exists():
                miss.append(p)
    return miss


def copy_30009_matches(root: Path, written: list[Path]) -> None:
    en_q = root / "data/quests/00999_t0_tutorial"
    ru_q = root / "data/l10n/ru/html/quests/00999_t0_tutorial"
    en_by_content: dict[str, str] = {}
    for p in en_q.glob("30009-first_talk-*.htm"):
        en_by_content.setdefault(p.read_text(encoding="utf-8"), p.name)
    helpers = ("30400", "30131", "30575", "30530")
    for prefix in helpers:
        for en_path in sorted(en_q.glob(f"{prefix}-first_talk-*.htm")):
            ru_path = ru_q / en_path.name
            if ru_path.exists():
                continue
            src_name = en_by_content.get(en_path.read_text(encoding="utf-8"))
            if not src_name:
                continue
            ru_src = ru_q / src_name
            if not ru_src.exists():
                continue
            ru_path.parent.mkdir(parents=True, exist_ok=True)
            ru_path.write_text(ru_src.read_text(encoding="utf-8"), encoding="utf-8")
            written.append(ru_path)


def copy_guide_shells(root: Path, written: list[Path]) -> None:
    ru_d = root / "data/l10n/ru/html/default"
    ref_main = (ru_d / "30598.htm").read_text(encoding="utf-8")
    ref_12 = (ru_d / "30598-12.htm").read_text(encoding="utf-8")
    ref_14 = (ru_d / "30598-14.htm").read_text(encoding="utf-8")
    for pid in (30599, 30600, 30601, 30602):
        for name, body in ((f"{pid}.htm", ref_main), (f"{pid}-12.htm", ref_12), (f"{pid}-14.htm", ref_14)):
            ru_path = ru_d / name
            if ru_path.exists():
                continue
            ru_path.write_text(body, encoding="utf-8")
            written.append(ru_path)


def apply_manual_translations(root: Path, written: list[Path]) -> None:
    for en_path in list_missing(root):
        if en_path.is_relative_to(root / "data/quests"):
            rel = f"quests/00999_t0_tutorial/{en_path.name}"
            ru_path = root / "data/l10n/ru/html/quests/00999_t0_tutorial" / en_path.name
        else:
            rel = f"default/{en_path.name}"
            ru_path = root / "data/l10n/ru/html/default" / en_path.name
        if ru_path.exists():
            continue
        en_body = en_path.read_text(encoding="utf-8")
        digest = sha1(en_body)
        ru_body = RU_BY_EN_SHA1.get(digest)
        if ru_body is None:
            print(f"MISSING TRANSLATION: {rel} sha1={digest}", file=sys.stderr)
            continue
        ru_path.parent.mkdir(parents=True, exist_ok=True)
        ru_path.write_text(ru_body, encoding="utf-8")
        written.append(ru_path)


def main() -> int:
    root = repo_root()
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    written: list[Path] = []
    copy_30009_matches(root, written)
    copy_guide_shells(root, written)
    apply_manual_translations(root, written)
    still = list_missing(root)
    print(f"Wrote {len(written)} files under data/l10n/ru/html")
    if still:
        print(f"Still missing ({len(still)}):", file=sys.stderr)
        for p in still:
            print(f"  {p.relative_to(root)}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
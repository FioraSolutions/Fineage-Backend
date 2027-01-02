#!/usr/bin/env python3
"""Ensure data/l10n/<locale>/strings.json has the same keys as data/l10n/en/strings.json.

With --write, copies missing keys from English into the target locale (values stay English until translated).
Exits 1 when keys differ and --write was not passed.
"""
from __future__ import annotations

import argparse
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
EN = ROOT / "data" / "l10n" / "en" / "strings.json"


def load_keys(path: pathlib.Path) -> dict[str, str]:
    data = json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(data, dict):
        raise SystemExit(f"{path} must be a JSON object")
    return {str(k): str(v) for k, v in data.items()}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("locale", nargs="?", default="ru", help="Locale folder under data/l10n (default: ru)")
    parser.add_argument("--write", action="store_true", help="Add missing keys from en with English values")
    args = parser.parse_args()

    en = load_keys(EN)
    target_path = ROOT / "data" / "l10n" / args.locale / "strings.json"
    if not target_path.is_file():
        raise SystemExit(f"missing {target_path}")

    locale_table = load_keys(target_path)
    missing = sorted(set(en) - set(locale_table))
    extra = sorted(set(locale_table) - set(en))
    if not missing and not extra:
        return 0

    if missing:
        print(f"{args.locale}: missing {len(missing)} key(s):", ", ".join(missing))
    if extra:
        print(f"{args.locale}: extra {len(extra)} key(s):", ", ".join(extra))

    if args.write and missing:
        for key in missing:
            locale_table[key] = en[key]
        ordered = {k: locale_table[k] for k in sorted(locale_table)}
        target_path.write_text(
            json.dumps(ordered, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
        )
        print(f"wrote {target_path}")
        extra = sorted(set(locale_table) - set(en))
        if extra:
            return 1
        return 0

    return 1


if __name__ == "__main__":
    sys.exit(main())
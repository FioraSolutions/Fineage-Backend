#!/usr/bin/env python3
"""Writes the quest golden catalogue: one scenario per quest, plus a manifest of every quest.

Every scenario is produced by :mod:`quest_golden.oracle`, which executes the pinned Mobius CT0 quest
script in-memory. A quest whose script cannot be modelled is not approximated: it is listed in the
manifest as ``no-golden`` with the concrete reason.

Usage: tools/quest_golden/emit.py [--mobius DIR] [--out data/quest-goldens] [--only 1,3,16]
"""
from __future__ import annotations

import argparse
import glob
import json
import os
import re
import signal
import sys
import traceback

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from quest_golden import engine, oracle  # noqa: E402
from quest_golden.oracle import NoGolden  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
# Wall clock is a safety net for a runaway interpreter loop inside one action, not a modelling decision: the
# search's own bound is the deterministic WORK_BUDGET in oracle.py. Raise it with ``QG_PER_QUEST_SECONDS``.
PER_QUEST_SECONDS = int(os.environ.get("QG_PER_QUEST_SECONDS", "120"))


class _Timeout(Exception):
    pass


def _alarm(_signum, _frame):
    raise _Timeout


def _slug(name: str) -> str:
    return re.sub(r"(?<!^)(?=[A-Z])", "-", name.replace("Q", "", 1)).lower()


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--mobius", default=os.path.join(ROOT, "ref/mobius-ct0-interlude"))
    ap.add_argument("--out", default=os.path.join(ROOT, "data/quest-goldens"))
    ap.add_argument("--only", default="")
    args = ap.parse_args()

    quests_dir = os.path.join(args.mobius, "dist/game/data/scripts/quests")
    only = {int(x) for x in args.only.split(",") if x.strip()}
    os.makedirs(args.out, exist_ok=True)
    signal.signal(signal.SIGALRM, _alarm)

    entries: list[dict] = []
    written: set[str] = set()
    paths = sorted(glob.glob(os.path.join(quests_dir, "Q*/Q*.java")))
    for path in paths:
        folder = os.path.basename(os.path.dirname(path))
        match = re.match(r"Q(\d{5})_(\w+)", folder)
        if not match:
            continue
        quest_id = int(match.group(1))
        if only and quest_id not in only:
            continue
        slug = _slug(match.group(2))
        signal.alarm(PER_QUEST_SECONDS)
        try:
            scenario = oracle.build(quest_id, path)
            scenario = engine.remap(ROOT, os.path.dirname(path), quest_id, scenario)
        except _Timeout:
            entries.append({"id": quest_id, "slug": slug, "status": "no-golden",
                            "reason": f"search did not finish within {PER_QUEST_SECONDS}s"})
            continue
        except engine.Unmapped as exc:
            entries.append({"id": quest_id, "slug": slug, "status": "no-golden",
                            "reason": f"datapack cannot address the traced path: {exc}"})
            continue
        except NoGolden as exc:
            entries.append({"id": quest_id, "slug": slug, "status": "no-golden", "reason": str(exc)})
            continue
        except Exception as exc:  # a generator bug must be visible, not silent
            entries.append({"id": quest_id, "slug": slug, "status": "no-golden",
                            "reason": f"generator error {type(exc).__name__}: {exc}"})
            traceback.print_exc()
            continue
        finally:
            signal.alarm(0)

        name = f"{quest_id:05d}_{slug}.json"
        scenario["slug"] = slug
        with open(os.path.join(args.out, name), "w", encoding="utf-8") as f:
            json.dump(scenario, f, indent=1, sort_keys=False)
            f.write("\n")
        written.add(name)
        entries.append({
            "id": quest_id,
            "slug": slug,
            "status": "golden",
            "file": name,
            "variant": scenario["variant"],
            "draws": scenario["draws"],
            "steps": len(scenario["steps"]),
        })

    if only:
        # ``--only`` regenerates a subset (e.g. to re-test one slow quest). The rest of the catalogue is what the
        # last full run produced, so its entries and files stay exactly as they are; deleting them would make a
        # one-quest debug run destroy every other golden.
        manifest_path = os.path.join(args.out, "manifest.json")
        if os.path.exists(manifest_path):
            with open(manifest_path, encoding="utf-8") as f:
                previous = json.load(f)["quests"]
            regenerated = {e["id"] for e in entries}
            entries.extend(entry for entry in previous if entry["id"] not in regenerated)
    else:
        for stale in glob.glob(os.path.join(args.out, "[0-9]*_*.json")):
            if os.path.basename(stale) not in written:
                os.remove(stale)

    entries.sort(key=lambda e: e["id"])
    manifest = {
        "source": "ref/mobius-ct0-interlude/dist/game/data/scripts/quests",
        "generator": "tools/quest_golden",
        "counts": {
            "total": len(entries),
            "golden": sum(1 for e in entries if e["status"] == "golden"),
            "noGolden": sum(1 for e in entries if e["status"] == "no-golden"),
        },
        "quests": entries,
    }
    with open(os.path.join(args.out, "manifest.json"), "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=1)
        f.write("\n")
    print(manifest["counts"])
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

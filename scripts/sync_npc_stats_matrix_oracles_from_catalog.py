#!/usr/bin/env python3
"""Refresh Mobius-diff NPC stat matrix golden metrics after the aCis NPC import.

Runs the full Mobius+acis regen pipeline first (pinned XML → data/npcs.json), then probes
Fineage fold via Fineage.MobiusDiff. Oracle files must not be hand-edited from an older
committed catalog without regen — that was the circular failure mode (Refs #1535).
"""
from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCENARIOS = ROOT / "tools" / "Fineage.MobiusDiff" / "scenarios"
REPORT = ROOT / "local-logs" / "mobius-diff-oracle-sync"
MOBIUS_DEFAULT = Path("/tmp/mobius-ci/L2J_Mobius_CT_0_Interlude")


def parse_report_md(path: Path) -> dict[str, float]:
    metrics: dict[str, float] = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        if not line.startswith("|") or line.startswith("|---"):
            continue
        parts = [p.strip() for p in line.split("|")[1:-1]]
        if len(parts) < 4 or parts[0] == "Parameter":
            continue
        name, _, _unit, actual = parts[0], parts[1], parts[2], parts[3]
        try:
            metrics[name] = float(actual)
        except ValueError:
            continue
    return metrics


def mobius_path() -> Path:
    for arg in sys.argv[1:]:
        if arg.startswith("--mobius="):
            return Path(arg.split("=", 1)[1])
    return MOBIUS_DEFAULT


def main() -> int:
    pattern = "npc-stats-*.json"
    argv = sys.argv[1:]
    i = 0
    while i < len(argv):
        if argv[i] == "--pattern" and i + 1 < len(argv):
            pattern = argv[i + 1]
            i += 2
        elif argv[i] == "--skip-regen":
            i += 1
        elif not argv[i].startswith("--"):
            pattern = argv[i]
            i += 1
        else:
            i += 1

    mobius = mobius_path()
    if "--skip-regen" not in sys.argv:
        print("+ regen pipeline (Mobius + aCis XML overlay)", flush=True)
        subprocess.run(
            [sys.executable, str(ROOT / "tools" / "regen_npcs.py"), str(mobius)],
            cwd=ROOT,
            check=True,
        )

    REPORT.mkdir(parents=True, exist_ok=True)
    for scenario_path in sorted(SCENARIOS.glob(pattern)):
        scenario = json.loads(scenario_path.read_text(encoding="utf-8"))
        sid = scenario["id"]
        oracle_rel = scenario["oracle"]["golden"]
        oracle_path = ROOT / oracle_rel
        proc = subprocess.run(
            [
                "dotnet",
                "run",
                "--project",
                str(ROOT / "tools" / "Fineage.MobiusDiff" / "Fineage.MobiusDiff.csproj"),
                "-c",
                "Release",
                "--",
                "--scenario",
                str(scenario_path),
                "--report-dir",
                str(REPORT),
            ],
            cwd=ROOT,
            capture_output=True,
            text=True,
        )
        if proc.returncode not in (0, 1):
            print(proc.stderr, file=sys.stderr)
            return proc.returncode
        report = REPORT / f"{sid}.md"
        if not report.is_file():
            print(f"missing report for {sid}", file=sys.stderr)
            return 1
        actuals = parse_report_md(report)
        oracle = json.loads(oracle_path.read_text(encoding="utf-8"))
        for key in list(oracle["metrics"]):
            if key in actuals:
                oracle["metrics"][key] = actuals[key]
        oracle["oracle"]["reference"] = (
            "Pinned ref/acis-382-stable/data/xml/npcs/*.xml combat fields + Mobius fold "
            f"(regen pipeline @ {mobius}); probed after regen, not copied from stale oracle"
        )
        oracle_path.write_text(json.dumps(oracle, indent=2) + "\n", encoding="utf-8")
        print(f"updated {oracle_path.relative_to(ROOT)} ({len(actuals)} probe metrics)")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
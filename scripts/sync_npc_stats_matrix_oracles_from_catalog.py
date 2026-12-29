#!/usr/bin/env python3
"""Refresh Mobius-diff NPC stat matrix golden metrics from the Fineage catalog (post aCis import)."""
from __future__ import annotations

import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCENARIOS = ROOT / "tools" / "Fineage.MobiusDiff" / "scenarios"
REPORT = ROOT / "local-logs" / "mobius-diff-oracle-sync"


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


def main() -> int:
    import sys

    pattern = sys.argv[1] if len(sys.argv) > 1 else "npc-stats-*.json"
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
            "Fineage data/npcs.json (aCis C6 wholesale + Mobius fold); refreshed from catalog probe"
        )
        oracle_path.write_text(json.dumps(oracle, indent=2) + "\n", encoding="utf-8")
        print(f"updated {oracle_path.relative_to(ROOT)} ({len(actuals)} probe metrics)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
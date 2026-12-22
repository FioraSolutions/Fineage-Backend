#!/usr/bin/env python3
"""Issue #811 / #808 batch 6: wire remaining Mobius kill gaps and tutorial structural ops.

  python3 scripts/wire_mobius_kill_targets.py 335 336 348 385 508 509 646 649 659
  # Q255/Q999 bootstrap rows (create/start/complete for quest_status) are committed in quest.json.

After: python3 tools/quest_status.py --mobius .cache/l2j-mobius/L2J_Mobius_CT_0_Interlude
"""
from __future__ import annotations

import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
KILL = (335, 336, 348, 385, 508, 509, 646, 649, 659)


def main() -> None:
    args = [sys.executable, str(ROOT / "scripts" / "wire_mobius_kill_targets.py")] + [str(q) for q in KILL]
    subprocess.check_call(args)
    import questio

    questio.ensure_meta(reference="Mobius CT_0 partial batch6 (#811) via scripts/gen_quests_partial_batch6.py")
    print("batch6 done")


if __name__ == "__main__":
    main()
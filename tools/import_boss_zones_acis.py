#!/usr/bin/env python3
"""Backward-compatible entry point — use tools/import_acis_zones.py."""

from __future__ import annotations

import sys
from pathlib import Path

_TOOLS = Path(__file__).resolve().parent
if str(_TOOLS) not in sys.path:
    sys.path.insert(0, str(_TOOLS))

from import_acis_zones import main

if __name__ == "__main__":
    main()
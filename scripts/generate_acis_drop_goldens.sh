#!/usr/bin/env bash
# Regenerate data/acis-drop-goldens.json from pinned aCis drop oracle.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
ORACLE_DIR="$ROOT/tools/acis-drop-oracle"
javac "$ORACLE_DIR"/PinnedAcisDropRoller.java "$ORACLE_DIR"/AcisDropOracle.java
java -cp "$ORACLE_DIR" AcisDropOracle > "$ROOT/data/acis-drop-goldens.json"
echo "wrote $ROOT/data/acis-drop-goldens.json"
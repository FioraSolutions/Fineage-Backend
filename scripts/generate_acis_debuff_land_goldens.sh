#!/usr/bin/env bash
# Regenerate data/acis-debuff-land-goldens.json from pinned aCis Formulas.java (via oracle).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
ORACLE_DIR="$ROOT/tools/acis-debuff-land-oracle"
javac "$ORACLE_DIR/AcisDebuffLandOracle.java"
java -cp "$ORACLE_DIR" AcisDebuffLandOracle > "$ROOT/data/acis-debuff-land-goldens.json"
echo "wrote $ROOT/data/acis-debuff-land-goldens.json"
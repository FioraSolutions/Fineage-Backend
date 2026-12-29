#!/usr/bin/env bash
# Regenerate data/acis-debuff-land-goldens.json from pinned aCis Formulas.java (slice + oracle).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
ORACLE_DIR="$ROOT/tools/acis-debuff-land-oracle"
python3 "$ROOT/scripts/sync_acis_debuff_land_oracle_from_pin.py"
javac "$ORACLE_DIR/PinnedAcisDebuffLandFormulas.java" "$ORACLE_DIR/AcisDebuffLandOracle.java"
java -cp "$ORACLE_DIR" AcisDebuffLandOracle > "$ROOT/data/acis-debuff-land-goldens.json"
echo "wrote $ROOT/data/acis-debuff-land-goldens.json"
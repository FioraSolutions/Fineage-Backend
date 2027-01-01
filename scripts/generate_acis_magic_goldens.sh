#!/usr/bin/env bash
# Regenerate data/acis-magic-goldens.json from pinned aCis Formulas.java (magic oracle).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
ORACLE_DIR="$ROOT/tools/acis-magic-oracle"
javac "$ORACLE_DIR/PinnedAcisMagicFormulas.java" "$ORACLE_DIR/AcisMagicOracle.java"
java -cp "$ORACLE_DIR" AcisMagicOracle > "$ROOT/data/acis-magic-goldens.json"
echo "wrote $ROOT/data/acis-magic-goldens.json"
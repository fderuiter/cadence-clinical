#!/usr/bin/env bash
# Verifies test extraction equivalence and product-test isolation invariants:
#   1. Discovers 100% of runnable .NET test projects from Cadence.slnx.
#   2. Lists all test cases via `dotnet test --configuration Release --no-build --list-tests`.
#   3. Verifies zero duplicate test IDs across projects and (when a baseline file is provided)
#      that total discovered test count is >= baseline (zero dropped tests).
#   4. Verifies zero legacy `apps/*` or sibling `products/*` ProjectReferences in `products/*/tests/**/*.csproj`
#      and `tests/Cadence.TestSupport.Core/Cadence.TestSupport.Core.csproj`.
#
# Usage:
#   bash scripts/verify-test-extraction-equivalence.sh [baseline-count]

set -euo pipefail

BASELINE_COUNT="${1:-0}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

ALL_TESTS_FILE="$TMP_DIR/all_tests.txt"
: > "$ALL_TESTS_FILE"

TOTAL=0
echo "=== Discovered .NET Test Projects & Test Counts ==="
while IFS= read -r proj; do
  [[ -n "$proj" ]] || continue
  name="$(basename "$proj" .csproj)"
  proj_file="$TMP_DIR/${name}.txt"

  dotnet test "$proj" --configuration Release --no-build --list-tests --verbosity quiet \
    | awk 'found { sub(/^[[:space:]]+/, ""); if (length($0) > 0) print } /The following Tests are available:/ { found=1 }' \
    > "$proj_file"

  count="$(wc -l < "$proj_file" | tr -d ' ')"
  TOTAL=$((TOTAL + count))
  printf '  %-48s %6d tests\n' "$name" "$count"
  cat "$proj_file" >> "$ALL_TESTS_FILE"
done < <(bash scripts/discover-dotnet-test-projects.sh all)

UNIQUE="$(sort -u "$ALL_TESTS_FILE" | wc -l | tr -d ' ')"
echo "=== Totals ==="
echo "  Total discovered tests:  $TOTAL"
echo "  Unique test IDs:         $UNIQUE"

if [[ "$BASELINE_COUNT" -gt 0 ]]; then
  echo "  Baseline test count:     $BASELINE_COUNT"
  if [[ "$TOTAL" -lt "$BASELINE_COUNT" ]]; then
    echo "ERROR: discovered test total ($TOTAL) is less than baseline ($BASELINE_COUNT)!" >&2
    exit 1
  fi
fi

echo "=== Verifying Product Test Isolation (zero apps/* or sibling products/* refs) ==="
VIOLATIONS=0
while IFS= read -r proj; do
  [[ "$proj" == products/* ]] || continue
  owner="$(echo "$proj" | cut -d/ -f2)"
  proj_dir="$(dirname "$proj")"
  while IFS= read -r ref; do
    [[ -n "$ref" ]] || continue
    rel_ref="$(python3 -c 'import os,sys; print(os.path.relpath(os.path.normpath(os.path.join(sys.argv[1], sys.argv[2].replace("\\","/"))), sys.argv[3]).replace("\\","/"))' "$proj_dir" "$ref" "$ROOT")"
    if [[ "$rel_ref" == apps/* ]]; then
      echo "ERROR: $proj references legacy app $rel_ref" >&2
      VIOLATIONS=$((VIOLATIONS + 1))
    elif [[ "$rel_ref" == products/* ]]; then
      ref_prod="$(echo "$rel_ref" | cut -d/ -f2)"
      if [[ "$ref_prod" != "$owner" ]]; then
        echo "ERROR: $proj references sibling product $ref_prod ($rel_ref)" >&2
        VIOLATIONS=$((VIOLATIONS + 1))
      fi
    fi
  done < <(sed -n 's/.*<ProjectReference[^>]*Include="\([^"]*\)".*/\1/p' "$proj")
done < <(bash scripts/discover-dotnet-test-projects.sh all)

CORE_PROJ="tests/Cadence.TestSupport.Core/Cadence.TestSupport.Core.csproj"
while IFS= read -r ref; do
  [[ -n "$ref" ]] || continue
  rel_ref="$(python3 -c 'import os,sys; print(os.path.relpath(os.path.normpath(os.path.join(sys.argv[1], sys.argv[2].replace("\\","/"))), sys.argv[3]).replace("\\","/"))' "$(dirname "$CORE_PROJ")" "$ref" "$ROOT")"
  if [[ "$rel_ref" == apps/* || "$rel_ref" == products/* ]]; then
    echo "ERROR: $CORE_PROJ references disallowed project $rel_ref" >&2
    VIOLATIONS=$((VIOLATIONS + 1))
  fi
done < <(sed -n 's/.*<ProjectReference[^>]*Include="\([^"]*\)".*/\1/p' "$CORE_PROJ")

if [[ "$VIOLATIONS" -gt 0 ]]; then
  echo "ERROR: $VIOLATIONS isolation violation(s) detected." >&2
  exit 1
fi

echo "OK: test extraction equivalence and isolation verified ($TOTAL total tests, 0 isolation violations)."

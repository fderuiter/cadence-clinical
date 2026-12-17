#!/bin/bash
# Verifies that TRX evidence exists and passed for every planned .NET unit, architecture, and consumer test suite.
# Fails closed if any required assembly is missing, produced zero executed tests, or recorded any failure/error/timeout.
#
# Usage: scripts/check-dotnet-unit-test-results.sh [results-dir]
set -euo pipefail

results_dir="${1:-TestResults/gxp-unit}"
script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo_root="${2:-$(cd "$script_dir/.." && pwd)}"

required_assemblies=()
while IFS= read -r line; do
  if [ -n "$line" ]; then
    required_assemblies+=("$line")
  fi
done < <(bash "$script_dir/discover-dotnet-test-projects.sh" unit --format=assembly --root="$repo_root")

if [ "${#required_assemblies[@]}" -eq 0 ]; then
  echo "::error::No required .NET unit/architecture test assemblies discovered under '$repo_root'."
  exit 1
fi

if [ ! -d "$results_dir" ]; then
  echo "::error::Unit test TRX directory '$results_dir' does not exist."
  exit 1
fi

trx_files=()
while IFS= read -r line; do
  if [ -n "$line" ]; then
    trx_files+=("$line")
  fi
done < <(find "$results_dir" -maxdepth 2 -name '*.trx' 2>/dev/null | sort)

if [ "${#trx_files[@]}" -eq 0 ]; then
  echo "::error::No TRX reports found under '$results_dir'."
  exit 1
fi

for assembly in "${required_assemblies[@]}"; do
  matched_files=()
  for trx in "${trx_files[@]}"; do
    if grep -qF "$assembly" "$trx" 2>/dev/null; then
      matched_files+=("$trx")
    fi
  done

  if [ "${#matched_files[@]}" -eq 0 ]; then
    echo "::error::Missing required TRX report for '$assembly' under '$results_dir'."
    exit 1
  fi

  passed_count=0
  failed_count=0
  for trx in "${matched_files[@]}"; do
    p=$({ grep -o 'outcome="Passed"' "$trx" 2>/dev/null || true; } | wc -l | tr -d '[:space:]')
    f=$({ grep -Eo 'outcome="(Failed|Error|Timeout|Aborted|Disconnected)"' "$trx" 2>/dev/null || true; } | wc -l | tr -d '[:space:]')
    passed_count=$((passed_count + p))
    failed_count=$((failed_count + f))
  done

  if [ "$failed_count" -gt 0 ]; then
    echo "::error::TRX evidence for '$assembly' under '$results_dir' contains $failed_count failing/error/timeout test outcome(s)."
    exit 1
  fi

  if [ "$passed_count" -eq 0 ]; then
    echo "::error::TRX evidence for '$assembly' under '$results_dir' recorded zero passing tests."
    exit 1
  fi
done

echo "Verified .NET unit TRX evidence for all ${#required_assemblies[@]} required assemblies under '$results_dir' (${#trx_files[@]} TRX file(s))."

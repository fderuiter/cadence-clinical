#!/bin/bash
# Executes every discovered .NET test project for the requested tier (unit or postgres) using prebuilt Release binaries
# (--no-build) with failure-aware continuation so one failing suite never suppresses TRX evidence from sibling suites.
#
# Usage: scripts/run-dotnet-test-tier.sh <unit|postgres> <results-dir>
set -euo pipefail

tier="${1:-}"
results_dir="${2:-}"

if [ -z "$tier" ] || [ -z "$results_dir" ]; then
  echo "::error::Usage: scripts/run-dotnet-test-tier.sh <unit|postgres> <results-dir>" >&2
  exit 1
fi

if [ "$tier" != "unit" ] && [ "$tier" != "postgres" ]; then
  echo "::error::Unsupported test tier '$tier'. Expected 'unit' or 'postgres'." >&2
  exit 1
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

projects=()
while IFS= read -r line; do
  if [ -n "$line" ]; then
    projects+=("$line")
  fi
done < <(bash "$repo_root/scripts/discover-dotnet-test-projects.sh" "$tier" --format=path --root="$repo_root")

if [ "${#projects[@]}" -eq 0 ]; then
  echo "::error::No .NET test projects discovered for tier '$tier' in Cadence.slnx." >&2
  exit 1
fi

mkdir -p "$results_dir"

overall_exit=0
failed_projects=()

for proj in "${projects[@]}"; do
  proj_name="$(basename "$proj" .csproj)"
  safe_prefix="$(printf '%s' "$proj_name" | tr '[:upper:].-' '[:lower:]__' | tr -cd 'a-z0-9_')"
  echo "::group::dotnet test $proj ($tier)"
  if ! dotnet test "$proj" \
    --configuration Release \
    --no-build \
    --blame-hang-timeout 3m \
    --results-directory "$results_dir" \
    --logger "trx;LogFilePrefix=gxp_${safe_prefix}"; then
    overall_exit=1
    failed_projects+=("$proj")
  fi
  echo "::endgroup::"
done

if [ "$overall_exit" -ne 0 ]; then
  echo "::error::${#failed_projects[@]} test project(s) failed in tier '$tier': ${failed_projects[*]}" >&2
  exit "$overall_exit"
fi

echo "Executed all ${#projects[@]} discovered .NET test project(s) for tier '$tier' into '$results_dir'."

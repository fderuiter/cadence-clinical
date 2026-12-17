#!/bin/bash
# Discovers runnable .NET xUnit test projects from Cadence.slnx using <IsTestProject> and <CadenceTestTier> metadata.
# Matches Cadence.Compliance.SolutionTestDiscovery semantics so shell gates, CI jobs, and C# tooling stay in lockstep.
#
# Usage: scripts/discover-dotnet-test-projects.sh <unit|postgres|architecture|integration|e2e|all> [--format=path|assembly|dir] [--root=<repo-root>]
set -euo pipefail

tier_filter="${1:-all}"
shift || true

format="path"
repo_root=""

for arg in "$@"; do
  case "$arg" in
    --format=*) format="${arg#--format=}" ;;
    --root=*) repo_root="${arg#--root=}" ;;
    *)
      echo "::error::Unknown argument '$arg' passed to discover-dotnet-test-projects.sh" >&2
      exit 1
      ;;
  esac
done

if [ -z "$repo_root" ]; then
  repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
fi

slnx_path="$repo_root/Cadence.slnx"
if [ ! -f "$slnx_path" ]; then
  echo "::error::Cadence.slnx not found under '$repo_root'." >&2
  exit 1
fi

extract_tag() {
  local file="$1"
  local tag="$2"
  sed -n "s/.*<${tag}>\([^<]*\)<\/${tag}>.*/\1/p" "$file" | head -n 1 | tr -d '\r' | sed 's/^[[:space:]]*//;s/[[:space:]]*$//'
}

matches_filter() {
  local tier_lower="$1"
  case "$tier_filter" in
    all) return 0 ;;
    unit)
      [ "$tier_lower" = "unit" ] || [ "$tier_lower" = "architecture" ]
      return $?
      ;;
    postgres)
      [ "$tier_lower" = "integration" ] || [ "$tier_lower" = "e2e" ]
      return $?
      ;;
    architecture)
      [ "$tier_lower" = "architecture" ]
      return $?
      ;;
    integration)
      [ "$tier_lower" = "integration" ]
      return $?
      ;;
    e2e)
      [ "$tier_lower" = "e2e" ]
      return $?
      ;;
    *)
      echo "::error::Unsupported tier filter '$tier_filter'. Expected unit, postgres, architecture, integration, e2e, or all." >&2
      exit 1
      ;;
  esac
}

results=()
while IFS= read -r raw_path; do
  [ -z "$raw_path" ] && continue
  rel_path="${raw_path//\\//}"
  full_path="$repo_root/$rel_path"
  [ -f "$full_path" ] || continue

  is_test_project="$(extract_tag "$full_path" "IsTestProject" | tr '[:upper:]' '[:lower:]')"
  if [ "$is_test_project" = "false" ]; then
    continue
  fi

  has_test_sdk=0
  if grep -q 'Include="Microsoft.NET.Test.Sdk"' "$full_path" 2>/dev/null; then
    has_test_sdk=1
  fi

  if [ "$is_test_project" != "true" ] && [ "$has_test_sdk" -eq 0 ]; then
    continue
  fi

  tier_raw="$(extract_tag "$full_path" "CadenceTestTier")"
  if [ -z "$tier_raw" ]; then
    tier_lower="unit"
  else
    tier_lower="$(printf '%s' "$tier_raw" | tr '[:upper:]' '[:lower:]')"
  fi

  case "$tier_lower" in
    unit|architecture|integration|e2e) ;;
    *)
      echo "::error::Unsupported <CadenceTestTier>${tier_raw}</CadenceTestTier> in '${rel_path}'." >&2
      exit 1
      ;;
  esac

  if ! matches_filter "$tier_lower"; then
    continue
  fi

  assembly_name="$(extract_tag "$full_path" "AssemblyName")"
  if [ -z "$assembly_name" ]; then
    assembly_name="$(basename "$rel_path" .csproj)"
  fi

  case "$format" in
    path) results+=("$rel_path") ;;
    assembly) results+=("${assembly_name}.dll") ;;
    dir) results+=("$(dirname "$rel_path")") ;;
    *)
      echo "::error::Unsupported format '$format'. Expected path, assembly, or dir." >&2
      exit 1
      ;;
  esac
done < <(sed -n 's/.*<Project[[:space:]][^>]*Path="\([^"]*\.csproj\)".*/\1/p' "$slnx_path" | tr -d '\r')

if [ "${#results[@]}" -gt 0 ]; then
  printf '%s\n' "${results[@]}" | LC_ALL=C sort
fi

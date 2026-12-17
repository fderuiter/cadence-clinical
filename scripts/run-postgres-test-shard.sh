#!/bin/bash
# Executes a deterministic shard of dynamically discovered PostgreSQL-backed .NET test projects using prebuilt Release
# binaries (--no-build), preserving xUnit [Collection(...)] boundaries and emitting shard-scoped TRX, *.database.txt,
# and shard manifest evidence for fan-in GxP verification.
#
# Usage:
#   scripts/run-postgres-test-shard.sh <integration-0|integration-1|integration-2|e2e> <results-dir> [--total-integration-shards=3] [--dry-run]
set -euo pipefail

shard="${1:-}"
results_dir="${2:-}"
shift 2 || true

total_integration_shards=3
dry_run=0

for arg in "$@"; do
  case "$arg" in
    --total-integration-shards=*) total_integration_shards="${arg#--total-integration-shards=}" ;;
    --dry-run) dry_run=1 ;;
    *)
      echo "::error::Unknown argument '$arg' passed to run-postgres-test-shard.sh" >&2
      exit 1
      ;;
  esac
done

if [ -z "$shard" ] || [ -z "$results_dir" ]; then
  echo "::error::Usage: scripts/run-postgres-test-shard.sh <integration-0|integration-1|integration-2|e2e> <results-dir> [--total-integration-shards=3] [--dry-run]" >&2
  exit 1
fi

if ! [[ "$total_integration_shards" =~ ^[1-9][0-9]*$ ]]; then
  echo "::error::Invalid --total-integration-shards value '${total_integration_shards}'. Expected a positive integer." >&2
  exit 1
fi

shard_mode=""
shard_index=""
if [ "$shard" = "e2e" ]; then
  shard_mode="e2e"
elif [[ "$shard" =~ ^integration-([0-9]+)$ ]]; then
  shard_mode="integration"
  shard_index="${BASH_REMATCH[1]}"
  if [ "$shard_index" -ge "$total_integration_shards" ]; then
    echo "::error::Shard index '${shard_index}' is out of range for total_integration_shards=${total_integration_shards}." >&2
    exit 1
  fi
else
  echo "::error::Unsupported shard '${shard}'. Expected 'integration-<index>' or 'e2e'." >&2
  exit 1
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

mkdir -p "$results_dir"

extract_tag() {
  local file="$1"
  local tag="$2"
  sed -n "s/.*<${tag}>\([^<]*\)<\/${tag}>.*/\1/p" "$file" | head -n 1 | tr -d '\r' | sed 's/^[[:space:]]*//;s/[[:space:]]*$//'
}

resolve_release_dll() {
  local proj="$1"
  local proj_dir assembly_name dll_path
  proj_dir="$(dirname "$proj")"
  assembly_name="$(extract_tag "$proj" "AssemblyName")"
  if [ -z "$assembly_name" ]; then
    assembly_name="$(basename "$proj" .csproj)"
  fi
  dll_path="$(find "$proj_dir/bin/Release" -maxdepth 2 -type f -name "${assembly_name}.dll" 2>/dev/null | LC_ALL=C sort | head -n 1)"
  if [ -z "$dll_path" ] || [ ! -f "$dll_path" ]; then
    echo "::error::Precompiled Release test assembly '${assembly_name}.dll' not found under '${proj_dir}/bin/Release'. Build Cadence.slnx in Release first." >&2
    exit 1
  fi
  printf '%s\n' "$dll_path"
}

# Prefix any newly written unscoped *.database.txt files with "<shard>." so parallel shards never collide on fan-in.
scope_database_evidence() {
  local dir="$1"
  local shard_prefix="$2"
  local file base
  while IFS= read -r file; do
    [ -z "$file" ] && continue
    base="$(basename "$file")"
    case "$base" in
      "${shard_prefix}".*|integration-*.database.txt|e2e.*.database.txt) continue ;;
    esac
    mv "$file" "${dir}/${shard_prefix}.${base}"
  done < <(find "$dir" -maxdepth 1 -type f -name '*.database.txt' 2>/dev/null | LC_ALL=C sort)
}

write_shard_meta() {
  local dir="$1"
  if [ -n "${GITHUB_SHA:-}" ] && [ -n "${GITHUB_RUN_ID:-}" ]; then
    {
      echo "GITHUB_SHA=${GITHUB_SHA}"
      echo "GITHUB_RUN_ID=${GITHUB_RUN_ID}"
      echo "GITHUB_RUN_ATTEMPT=${GITHUB_RUN_ATTEMPT:-1}"
      echo "SHARD=${shard}"
    } > "${dir}/shard-meta.env"
  fi
}

safe_shard="$(printf '%s' "$shard" | tr '[:upper:].-' '[:lower:]__' | tr -cd 'a-z0-9_')"
manifest_file="${results_dir}/shard-${shard}.manifest.txt"

if [ "$shard_mode" = "e2e" ]; then
  e2e_projects=()
  while IFS= read -r line; do
    [ -n "$line" ] && e2e_projects+=("$line")
  done < <(bash "$repo_root/scripts/discover-dotnet-test-projects.sh" e2e --format=path --root="$repo_root")

  if [ "${#e2e_projects[@]}" -eq 0 ]; then
    echo "::error::No E2E test projects discovered in Cadence.slnx." >&2
    exit 1
  fi

  {
    echo "shard=${shard}"
    echo "total_integration_shards=${total_integration_shards}"
    echo "project_count=${#e2e_projects[@]}"
    for proj in "${e2e_projects[@]}"; do
      echo "project=${proj}"
    done
  } > "$manifest_file"

  if [ "$dry_run" -eq 1 ]; then
    echo "Dry-run shard '${shard}': ${#e2e_projects[@]} E2E project(s): ${e2e_projects[*]}"
    exit 0
  fi

  overall_exit=0
  failed_projects=()
  for proj in "${e2e_projects[@]}"; do
    proj_name="$(basename "$proj" .csproj)"
    safe_prefix="$(printf '%s' "$proj_name" | tr '[:upper:].-' '[:lower:]__' | tr -cd 'a-z0-9_')"
    echo "::group::dotnet test $proj (shard: $shard)"
    if ! dotnet test "$proj" \
      --configuration Release \
      --no-build \
      --blame-hang-timeout 3m \
      --results-directory "$results_dir" \
      --logger "trx;LogFilePrefix=gxp_${safe_shard}_${safe_prefix}"; then
      overall_exit=1
      failed_projects+=("$proj")
    fi
    scope_database_evidence "$results_dir" "$shard"
    echo "::endgroup::"
  done

  write_shard_meta "$results_dir"

  if [ "$overall_exit" -ne 0 ]; then
    echo "::error::${#failed_projects[@]} E2E test project(s) failed in shard '${shard}': ${failed_projects[*]}" >&2
    exit "$overall_exit"
  fi

  echo "Executed all ${#e2e_projects[@]} E2E test project(s) for shard '${shard}' into '${results_dir}'."
  exit 0
fi

# Integration shard mode: discover all integration projects and partition deterministically by sorted class / [Collection].
integration_projects=()
while IFS= read -r line; do
  [ -n "$line" ] && integration_projects+=("$line")
done < <(bash "$repo_root/scripts/discover-dotnet-test-projects.sh" integration --format=path --root="$repo_root")

if [ "${#integration_projects[@]}" -eq 0 ]; then
  echo "::error::No integration test projects discovered in Cadence.slnx." >&2
  exit 1
fi

tmp_dir="$(mktemp -d)"
trap 'rm -rf "$tmp_dir"' EXIT

# Map [Collection(...)] attributes in project C# sources to simple class names so serialized xUnit collections
# (such as KernelPerformanceQuotaCollection and ExecutionFormMemoryQuotaCollection) stay atomic on a single shard.
declare -A class_collection_map=()
for proj in "${integration_projects[@]}"; do
  proj_dir="$(dirname "$proj")"
  while IFS=$'\t' read -r cls coll; do
    [ -z "$cls" ] && continue
    class_collection_map["${proj}|${cls}"]="$coll"
  done < <(
    # shellcheck disable=SC2016
    find "$proj_dir" -type f -name '*.cs' ! -path '*/bin/*' ! -path '*/obj/*' 2>/dev/null | LC_ALL=C sort | xargs -r awk '
      /\[Collection\(/ {
        line = $0
        sub(/^.*\[Collection\(/, "", line)
        sub(/\)\].*$/, "", line)
        gsub(/[[:space:]"]/, "", line)
        pending = line
        next
      }
      pending != "" && /^[[:space:]]*(public|internal|sealed|abstract|partial|static|[[:space:]])*class[[:space:]]+[A-Za-z_][A-Za-z0-9_]*/ {
        line = $0
        sub(/^.*class[[:space:]]+/, "", line)
        sub(/[^A-Za-z0-9_].*$/, "", line)
        if (line != "") {
          printf "%s\t%s\n", line, pending
        }
        pending = ""
        next
      }
      pending != "" && /^namespace[[:space:]]/ {
        pending = ""
      }
    '
  )
done

discovered_file="${tmp_dir}/discovered.lst"
units_file="${tmp_dir}/units.lst"
unit_members_file="${tmp_dir}/unit_members.tsv"
: > "$discovered_file"
: > "$units_file"
: > "$unit_members_file"

for proj in "${integration_projects[@]}"; do
  dll_path="$(resolve_release_dll "$proj")"
  fqn_file="${tmp_dir}/fqn_$(basename "$proj" .csproj).txt"
  dotnet vstest "$dll_path" --ListFullyQualifiedTests --ListTestsTargetPath:"$fqn_file" >/dev/null
  if [ ! -s "$fqn_file" ]; then
    echo "::error::No tests discovered from '${dll_path}' via dotnet vstest --ListFullyQualifiedTests." >&2
    exit 1
  fi

  while IFS= read -r cls; do
    [ -z "$cls" ] && continue
    printf '%s|%s\n' "$proj" "$cls" >> "$discovered_file"
    simple_cls="${cls##*.}"
    simple_cls="${simple_cls%%+*}"
    coll="${class_collection_map["${proj}|${simple_cls}"]:-}"
    if [ -n "$coll" ]; then
      unit_key="collection:${proj}|${coll}"
    else
      unit_key="class:${proj}|${cls}"
    fi
    printf '%s\n' "$unit_key" >> "$units_file"
    printf '%s\t%s\t%s\n' "$unit_key" "$proj" "$cls" >> "$unit_members_file"
  done < <(
    tr -d '\r' < "$fqn_file" | awk '
      NF > 0 {
        line = $0
        sub(/\(.*/, "", line)
        n = split(line, parts, ".")
        if (n >= 2) {
          cls = parts[1]
          for (i = 2; i < n; i++) {
            cls = cls "." parts[i]
          }
          print cls
        }
      }
    ' | LC_ALL=C sort -u
  )
done

LC_ALL=C sort -u "$discovered_file" -o "$discovered_file"
LC_ALL=C sort -u "$units_file" -o "$units_file"

assigned_units_file="${tmp_dir}/assigned_units.lst"
: > "$assigned_units_file"
unit_idx=0
while IFS= read -r unit_key; do
  [ -z "$unit_key" ] && continue
  if [ $((unit_idx % total_integration_shards)) -eq "$shard_index" ]; then
    printf '%s\n' "$unit_key" >> "$assigned_units_file"
  fi
  unit_idx=$((unit_idx + 1))
done < "$units_file"

assigned_file="${tmp_dir}/assigned.lst"
awk -F'\t' '
  NR == FNR { selected[$0] = 1; next }
  ($1 in selected) { printf "%s|%s\n", $2, $3 }
' "$assigned_units_file" "$unit_members_file" | LC_ALL=C sort -u > "$assigned_file"

discovered_count="$(wc -l < "$discovered_file" | tr -d ' ')"
assigned_count="$(wc -l < "$assigned_file" | tr -d ' ')"

{
  echo "shard=${shard}"
  echo "total_integration_shards=${total_integration_shards}"
  echo "discovered_count=${discovered_count}"
  echo "assigned_count=${assigned_count}"
  while IFS= read -r entry; do
    [ -n "$entry" ] && echo "discovered=${entry}"
  done < "$discovered_file"
  while IFS= read -r entry; do
    [ -n "$entry" ] && echo "assigned=${entry}"
  done < "$assigned_file"
} > "$manifest_file"

if [ "$dry_run" -eq 1 ]; then
  echo "Dry-run shard '${shard}': assigned ${assigned_count}/${discovered_count} integration test class(es) across ${#integration_projects[@]} project(s)."
  exit 0
fi

overall_exit=0
failed_projects=()
executed_projects=0

for proj in "${integration_projects[@]}"; do
  proj_classes=()
  while IFS='|' read -r entry_proj entry_cls; do
    if [ "$entry_proj" = "$proj" ] && [ -n "$entry_cls" ]; then
      proj_classes+=("$entry_cls")
    fi
  done < "$assigned_file"

  if [ "${#proj_classes[@]}" -eq 0 ]; then
    continue
  fi

  executed_projects=$((executed_projects + 1))
  filter=""
  for cls in "${proj_classes[@]}"; do
    if [ -n "$filter" ]; then
      filter="${filter}|"
    fi
    filter="${filter}FullyQualifiedName~${cls}."
  done

  proj_name="$(basename "$proj" .csproj)"
  safe_prefix="$(printf '%s' "$proj_name" | tr '[:upper:].-' '[:lower:]__' | tr -cd 'a-z0-9_')"
  echo "::group::dotnet test $proj (shard: $shard, ${#proj_classes[@]} classes)"
  if ! dotnet test "$proj" \
    --configuration Release \
    --no-build \
    --blame-hang-timeout 3m \
    --filter "$filter" \
    --results-directory "$results_dir" \
    --logger "trx;LogFilePrefix=gxp_${safe_shard}_${safe_prefix}"; then
    overall_exit=1
    failed_projects+=("$proj")
  fi
  scope_database_evidence "$results_dir" "$shard"
  echo "::endgroup::"
done

write_shard_meta "$results_dir"

if [ "$overall_exit" -ne 0 ]; then
  echo "::error::${#failed_projects[@]} integration test project(s) failed in shard '${shard}': ${failed_projects[*]}" >&2
  exit "$overall_exit"
fi

echo "Executed shard '${shard}' (${assigned_count}/${discovered_count} integration test classes across ${executed_projects} project(s)) into '${results_dir}'."

#!/bin/bash
# Fails when a PostgreSQL-backed test did not execute (#5325). The fixtures report a database test as NotExecuted
# when CADENCE_TEST_POSTGRES is missing, so a green run would hide it. The GitHub dotnet-tests job runs this after
# `dotnet test`; the local `cadence ci` applies the same rule (DatabaseTestEvidence).
#
# Usage: scripts/check-database-test-results.sh [repository-root]
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="${1:-$(cd "$script_dir/.." && pwd)}"
cd "$root"

db_assemblies=()
db_dirs=()
if [ -f "$root/Cadence.slnx" ]; then
  while IFS= read -r line; do
    if [ -n "$line" ]; then
      db_assemblies+=("$line")
    fi
  done < <(bash "$script_dir/discover-dotnet-test-projects.sh" postgres --format=assembly --root="$root")

  while IFS= read -r line; do
    if [ -n "$line" ]; then
      db_dirs+=("$line")
    fi
  done < <(bash "$script_dir/discover-dotnet-test-projects.sh" postgres --format=dir --root="$root")
fi

if [ "${#db_assemblies[@]}" -eq 0 ]; then
  db_assemblies=("Cadence.IntegrationTests.dll" "Cadence.E2ETests.dll")
fi
if [ "${#db_dirs[@]}" -eq 0 ]; then
  db_dirs=(tests/Cadence.IntegrationTests tests/Cadence.E2ETests)
fi

# Opt-in tests skipped by design in dotnet-tests unless their dedicated environment flag is set (DatabaseTestEvidence.OptInTests):
# - BenchmarkTenMillionEdgesTraceLatency / Benchmark_TenMillionEdges_TraceLatency (CADENCE_LINEAGE_BENCHMARK=1)
# - BenchmarkThreeHundredStudyFormsWorklistSqlLatencyAndAllocations / Benchmark_ThreeHundredStudyForms_WorklistSqlLatencyAndAllocations (CADENCE_FORM_QUERY_BENCHMARK=1)
# - BenchmarkThreeThousandStudyDocumentsProjectedReadsSqlScopeAndReconciledMutations / Benchmark_ThreeThousandStudyDocuments_ProjectedReadsSqlScopeAndReconciledMutations (CADENCE_ETMF_BENCHMARK=1)
# - BrowserCorrectionReachesTheDatabaseWithItsReason / BrowserCorrection_ReachesTheDatabaseWithItsReason (CADENCE_TEST_BROWSER=1, run in e2e-live-stack)
# - LiveStackBrowserE2EDrivesNonDemoWebThroughSigningProxyIntoPostgresWithoutMsw / LiveStackBrowserE2E_DrivesNonDemoWebThroughSigningProxyIntoPostgresWithoutMsw (CADENCE_TEST_BROWSER=1, run in e2e-live-stack)
# During GxP snapshots (CADENCE_GXP_SNAPSHOT=1), BrowserCorrectionReachesTheDatabaseWithItsReason is mandatory (ADR-2531) and must pass in at least one TRX report.
browser_pattern='BrowserCorrection_?ReachesTheDatabaseWithItsReason'
snapshot_mode=0
case "${CADENCE_GXP_SNAPSHOT:-}" in
  1|[Tt][Rr][Uu][Ee]) snapshot_mode=1 ;;
esac

verify_browser_snapshot_evidence() {
  local trx_files=("$@")
  local passed=0
  local failed=0
  local line
  while IFS= read -r line; do
    [ -z "$line" ] && continue
    if printf '%s\n' "$line" | grep -q 'outcome="Passed"'; then
      passed=$((passed + 1))
    elif printf '%s\n' "$line" | grep -Eq 'outcome="(Failed|Error|Timeout|Aborted|Disconnected)"'; then
      failed=$((failed + 1))
    fi
  done < <(awk '{ gsub(/<UnitTestResult/, "\n<UnitTestResult"); gsub(/>/, ">\n"); print }' "${trx_files[@]}" 2>/dev/null | grep -F '<UnitTestResult' | grep -E "$browser_pattern" || true)

  if [ "$failed" -gt 0 ] || [ "$passed" -eq 0 ]; then
    echo "::error::Mandatory browser-to-database test BrowserCorrectionReachesTheDatabaseWithItsReason did not pass in TRX evidence (CADENCE_GXP_SNAPSHOT=1 requires accessibility-e2e TRX evidence with CADENCE_TEST_BROWSER=1)."
    exit 1
  fi
}

optin='Benchmark_?TenMillionEdges_?TraceLatency|Benchmark_?ThreeHundredStudyForms_?WorklistSqlLatencyAndAllocations|Benchmark_?ThreeThousandStudyDocuments_?ProjectedReadsSqlScopeAndReconciledMutations|BrowserCorrection_?ReachesTheDatabaseWithItsReason|LiveStackBrowserE2E_?DrivesNonDemoWebThroughSigningProxyIntoPostgresWithoutMsw'

if [ -d "TestResults/gxp" ]; then
  gxp_trx=()
  while IFS= read -r line; do
    if [ -n "$line" ]; then
      gxp_trx+=("$line")
    fi
  done < <(find TestResults/gxp -maxdepth 2 -name '*.trx' 2>/dev/null | sort)
  if [ "${#gxp_trx[@]}" -eq 0 ]; then
    echo "::error::No TRX reports found under TestResults/gxp, so database tests cannot be verified."
    exit 1
  fi

  db_evidence=()
  while IFS= read -r line; do
    if [ -n "$line" ]; then
      db_evidence+=("$line")
    fi
  done < <(find TestResults/gxp -maxdepth 2 -name '*.database.txt' 2>/dev/null | sort)
  if [ "${#db_evidence[@]}" -eq 0 ]; then
    echo "::error::No *.database.txt fixture evidence found under TestResults/gxp."
    exit 1
  fi

  shard_manifests=()
  while IFS= read -r line; do
    if [ -n "$line" ]; then
      shard_manifests+=("$line")
    fi
  done < <(find TestResults/gxp -maxdepth 2 -name 'shard-*.manifest.txt' 2>/dev/null | LC_ALL=C sort)

  if [ "${#shard_manifests[@]}" -gt 0 ]; then
    manifest_dir="$(dirname "${shard_manifests[0]}")"
    expected_total=""
    for mf in "${shard_manifests[@]}"; do
      total_val="$(awk -F= '$1 == "total_integration_shards" { print $2; exit }' "$mf")"
      if [ -n "$total_val" ]; then
        if [ -z "$expected_total" ]; then
          expected_total="$total_val"
        elif [ "$expected_total" != "$total_val" ]; then
          echo "::error::Inconsistent total_integration_shards across shard manifests ('${expected_total}' vs '${total_val}')."
          exit 1
        fi
      fi
    done

    if ! [[ "$expected_total" =~ ^[1-9][0-9]*$ ]]; then
      echo "::error::Shard manifests found under TestResults/gxp are missing a valid total_integration_shards header."
      exit 1
    fi

    if [ ! -f "${manifest_dir}/shard-e2e.manifest.txt" ]; then
      echo "::error::Missing required shard manifest 'shard-e2e.manifest.txt' under ${manifest_dir}."
      exit 1
    fi

    shard_tmp="$(mktemp -d)"
    trap 'rm -rf "$shard_tmp"' EXIT
    baseline_discovered="${shard_tmp}/baseline_discovered.lst"
    all_assigned="${shard_tmp}/all_assigned.lst"
    : > "$all_assigned"

    for ((idx = 0; idx < expected_total; idx++)); do
      shard_mf="${manifest_dir}/shard-integration-${idx}.manifest.txt"
      if [ ! -f "$shard_mf" ]; then
        echo "::error::Missing required shard manifest 'shard-integration-${idx}.manifest.txt' under ${manifest_dir}."
        exit 1
      fi

      cur_discovered="${shard_tmp}/discovered_${idx}.lst"
      awk -F= '$1 == "discovered" { sub(/^discovered=/, ""); print }' "$shard_mf" | LC_ALL=C sort -u > "$cur_discovered"
      if [ ! -s "$cur_discovered" ]; then
        echo "::error::Shard manifest '${shard_mf}' recorded zero discovered integration test classes."
        exit 1
      fi

      if [ "$idx" -eq 0 ]; then
        cp "$cur_discovered" "$baseline_discovered"
      elif ! cmp -s "$baseline_discovered" "$cur_discovered"; then
        echo "::error::Shard manifest '${shard_mf}' discovered a different integration test class universe than shard-integration-0."
        exit 1
      fi

      awk -F= '$1 == "assigned" { sub(/^assigned=/, ""); print }' "$shard_mf" >> "$all_assigned"
    done

    sorted_assigned="${shard_tmp}/sorted_assigned.lst"
    unique_assigned="${shard_tmp}/unique_assigned.lst"
    LC_ALL=C sort "$all_assigned" > "$sorted_assigned"
    LC_ALL=C sort -u "$all_assigned" > "$unique_assigned"

    if ! cmp -s "$sorted_assigned" "$unique_assigned"; then
      echo "::error::Duplicate integration test class assignments detected across shard manifests under ${manifest_dir}."
      exit 1
    fi

    if ! cmp -s "$baseline_discovered" "$unique_assigned"; then
      echo "::error::Integration shard manifests under ${manifest_dir} do not cover 100% of discovered integration test classes."
      exit 1
    fi
  fi

  db_trx=()
  for assembly in "${db_assemblies[@]}"; do
    matched=0
    for trx in "${gxp_trx[@]}"; do
      if grep -qF "$assembly" "$trx" 2>/dev/null; then
        db_trx+=("$trx")
        matched=1
      fi
    done
    if [ "$matched" -eq 0 ]; then
      echo "::error::No TRX report found for $assembly under TestResults/gxp, so database tests cannot be verified."
      exit 1
    fi
  done

  unique_db_trx=()
  while IFS= read -r line; do
    if [ -n "$line" ]; then
      unique_db_trx+=("$line")
    fi
  done < <(printf '%s\n' "${db_trx[@]}" | sort -u)
  if [ "$snapshot_mode" -eq 1 ]; then
    verify_browser_snapshot_evidence "${unique_db_trx[@]}"
  fi

  skipped=$(grep -h 'outcome="NotExecuted"' "${unique_db_trx[@]}" 2>/dev/null | grep -Evc "$optin" || true)
  if [ "$skipped" -gt 0 ]; then
    echo "::error::$skipped PostgreSQL-backed test(s) did not execute. Check that CADENCE_TEST_POSTGRES reaches a PostgreSQL 18 service (docs/CI.md)."
    exit 1
  fi

  echo "All PostgreSQL-backed tests executed (${#unique_db_trx[@]} database TRX report(s) and ${#db_evidence[@]} fixture evidence file(s) checked under TestResults/gxp)."
  exit 0
fi

dirs=("${db_dirs[@]}")

all_dir_trx=()
trx_count=0
for dir in "${dirs[@]}"; do
  dir_trx=()
  while IFS= read -r line; do
    if [ -n "$line" ]; then
      dir_trx+=("$line")
    fi
  done < <(find "$dir" -name '*.trx' 2>/dev/null | sort)
  if [ "${#dir_trx[@]}" -eq 0 ]; then
    echo "::error::No TRX report found under $dir, so database tests cannot be verified."
    exit 1
  fi
  all_dir_trx+=("${dir_trx[@]}")
  trx_count=$((trx_count + ${#dir_trx[@]}))
done

if [ "$snapshot_mode" -eq 1 ]; then
  verify_browser_snapshot_evidence "${all_dir_trx[@]}"
fi

skipped=$(grep -h 'outcome="NotExecuted"' "${all_dir_trx[@]}" 2>/dev/null | grep -Evc "$optin" || true)
if [ "$skipped" -gt 0 ]; then
  echo "::error::$skipped PostgreSQL-backed test(s) did not execute. Check that CADENCE_TEST_POSTGRES reaches a PostgreSQL 18 service (docs/CI.md)."
  exit 1
fi

echo "All PostgreSQL-backed tests executed ($trx_count TRX report(s) checked)."

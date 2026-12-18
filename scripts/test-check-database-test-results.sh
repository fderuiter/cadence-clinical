#!/bin/bash
# Proves the database-test gate (check-database-test-results.sh) fails on a skipped database test and passes on a
# clean run. Each case builds a throwaway repository tree with synthetic TRX reports; no test is run.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
gate="$here/check-database-test-results.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# A TRX with one passed and one not-executed (skipped) result, the shape a run without CADENCE_TEST_POSTGRES produces.
skipped_trx='<TestRun><Results>
<UnitTestResult testName="Kernel.Passes" outcome="Passed" />
<UnitTestResult testName="Kernel.SkippedWithoutPostgres" outcome="NotExecuted" />
</Results></TestRun>'

passing_trx='<TestRun><Results><UnitTestResult testName="Kernel.Passes" outcome="Passed" /></Results></TestRun>'

benchmark_only_trx='<TestRun><Results>
<UnitTestResult testName="LineageBenchmarkPostgresTests.BenchmarkTenMillionEdgesTraceLatency" outcome="NotExecuted" />
<UnitTestResult testName="Benchmark_TenMillionEdges_TraceLatency" outcome="NotExecuted" />
<UnitTestResult testName="FormQueryWorklistBenchmarkPostgresTests.BenchmarkThreeHundredStudyFormsWorklistSqlLatencyAndAllocations" outcome="NotExecuted" />
<UnitTestResult testName="Benchmark_ThreeHundredStudyForms_WorklistSqlLatencyAndAllocations" outcome="NotExecuted" />
<UnitTestResult testName="EtmfReadProjectionBenchmarkPostgresTests.BenchmarkThreeThousandStudyDocumentsProjectedReadsSqlScopeAndReconciledMutations" outcome="NotExecuted" />
<UnitTestResult testName="Benchmark_ThreeThousandStudyDocuments_ProjectedReadsSqlScopeAndReconciledMutations" outcome="NotExecuted" />
</Results></TestRun>'

benchmark_display_name_trx='<TestRun><Results>
<UnitTestResult testName="Benchmark_TenMillionEdges_TraceLatency" outcome="NotExecuted" />
</Results></TestRun>'

browser_optin_trx='<TestRun><Results>
<UnitTestResult testName="BrowserCorrection_ReachesTheDatabaseWithItsReason" outcome="NotExecuted" />'
browser_optin_trx+=$'\n<UnitTestResult testName="LiveStackBrowserE2E_DrivesNonDemoWebThroughSigningProxyIntoPostgresWithoutMsw" outcome="NotExecuted" />' # pragma: allowlist secret
browser_optin_trx+=$'\n</Results></TestRun>'

# new_tree <name> <integration-trx> [e2e-trx]: writes non-empty reports and prints the tree root.
new_tree() {
  local root="$work/$1"
  mkdir -p "$root/tests/Cadence.IntegrationTests/TestResults" "$root/tests/Cadence.E2ETests/TestResults"
  if [ "${2:-}" != "" ]; then
    printf '%s\n' "$2" > "$root/tests/Cadence.IntegrationTests/TestResults/report_dotnet.trx"
  fi
  if [ "${3:-}" != "" ]; then
    printf '%s\n' "$3" > "$root/tests/Cadence.E2ETests/TestResults/report_dotnet.trx"
  fi
  echo "$root"
}

failures=0

# expect <case> <expected-exit> <tree>: runs the gate in non-snapshot mode and checks its exit status.
expect() {
  local name="$1" want="$2" root="$3" got=0
  env -u CADENCE_GXP_SNAPSHOT bash "$gate" "$root" >/dev/null 2>&1 || got=$?
  if [ "$got" -ne "$want" ]; then
    echo "FAIL: $name: exit $got, expected $want"
    failures=$((failures + 1))
  else
    echo "ok: $name"
  fi
}

expect "fails on a skipped database test" 1 "$(new_tree skipped "$skipped_trx" "$passing_trx")"
expect "passes when every database test executed" 0 "$(new_tree passing "$passing_trx" "$passing_trx")"
expect "ignores the opt-in lineage benchmark" 0 "$(new_tree benchmark "$benchmark_only_trx" "$passing_trx")"
expect "ignores the opt-in lineage benchmark DisplayName" 0 "$(new_tree benchmark_display "$benchmark_display_name_trx" "$passing_trx")"
expect "ignores the opt-in browser correction check" 0 "$(new_tree browser_optin "$browser_optin_trx" "$passing_trx")"
expect "fails when Cadence.E2ETests produces no TRX report" 1 "$(new_tree missing_e2e "$passing_trx" "")"
expect "fails when Cadence.IntegrationTests produces no TRX report" 1 "$(new_tree missing_integration "" "$passing_trx")"
expect "fails when no TRX reports exist" 1 "$(mkdir -p "$work/none/tests/Cadence.IntegrationTests" && echo "$work/none")"

new_gxp_tree() {
  local root="$work/$1"
  mkdir -p "$root/TestResults/gxp"
  if [ "${2:-}" != "" ]; then
    printf '%s\n' "$2" > "$root/TestResults/gxp/gxp_integration.trx"
  fi
  if [ "${3:-}" != "" ]; then
    printf '%s\n' "$3" > "$root/TestResults/gxp/gxp_e2e.trx"
  fi
  if [ "${4:-}" != "" ]; then
    printf '%s\n' "$4" > "$root/TestResults/gxp/kernel.database.txt"
  fi
  if [ "${5:-}" != "" ]; then
    printf '%s\n' "$5" > "$root/TestResults/gxp/gxp_unit.trx"
  fi
  echo "$root"
}

gxp_integration_pass='<TestRun><TestDefinitions><UnitTest id="1"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Sample" name="Passes" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="1" testName="Sample.Passes" outcome="Passed" /></Results></TestRun>'
gxp_integration_optin='<TestRun><TestDefinitions><UnitTest id="1"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Sample" name="Passes" /></UnitTest><UnitTest id="2"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Cadence.IntegrationTests.Kernel.LineageBenchmarkPostgresTests" name="BenchmarkTenMillionEdgesTraceLatency" /></UnitTest><UnitTest id="3"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Cadence.IntegrationTests.Kernel.KernelObservationHostPostgresTests" name="BrowserCorrectionReachesTheDatabaseWithItsReason" /></UnitTest><UnitTest id="4"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Cadence.IntegrationTests.Folio.Ecrf.FormQueryWorklistBenchmarkPostgresTests" name="BenchmarkThreeHundredStudyFormsWorklistSqlLatencyAndAllocations" /></UnitTest><UnitTest id="5"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Cadence.IntegrationTests.Etmf.EtmfReadProjectionBenchmarkPostgresTests" name="BenchmarkThreeThousandStudyDocumentsProjectedReadsSqlScopeAndReconciledMutations" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="1" testName="Sample.Passes" outcome="Passed" /><UnitTestResult testId="2" testName="Benchmark_TenMillionEdges_TraceLatency" outcome="NotExecuted" /><UnitTestResult testId="3" testName="BrowserCorrection_ReachesTheDatabaseWithItsReason" outcome="NotExecuted" /><UnitTestResult testId="4" testName="Benchmark_ThreeHundredStudyForms_WorklistSqlLatencyAndAllocations" outcome="NotExecuted" /><UnitTestResult testId="5" testName="Benchmark_ThreeThousandStudyDocuments_ProjectedReadsSqlScopeAndReconciledMutations" outcome="NotExecuted" /></Results></TestRun>'
gxp_integration_skip='<TestRun><TestDefinitions><UnitTest id="1"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Sample" name="SkippedDb" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="1" testName="Sample.SkippedDb" outcome="NotExecuted" /></Results></TestRun>'
gxp_e2e_pass='<TestRun><TestDefinitions><UnitTest id="2"><TestMethod codeBase="/bin/Cadence.E2ETests.dll" className="Sample" name="Flow" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="2" testName="Sample.Flow" outcome="Passed" /></Results></TestRun>'
gxp_unit_skip='<TestRun><TestDefinitions><UnitTest id="3"><TestMethod codeBase="/bin/Cadence.UnitTests.dll" className="Sample" name="UnitSkip" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="3" testName="Sample.UnitSkip" outcome="NotExecuted" /></Results></TestRun>'
gxp_db_txt='fixture=kernel
server_version=18.1'

gxp_browser_pass='<TestRun><TestDefinitions><UnitTest id="9"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Cadence.IntegrationTests.Kernel.KernelObservationHostPostgresTests" name="BrowserCorrectionReachesTheDatabaseWithItsReason" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="9" testName="BrowserCorrection_ReachesTheDatabaseWithItsReason" outcome="Passed" /></Results></TestRun>'
gxp_browser_fail='<TestRun><TestDefinitions><UnitTest id="9"><TestMethod codeBase="/bin/Cadence.IntegrationTests.dll" className="Cadence.IntegrationTests.Kernel.KernelObservationHostPostgresTests" name="BrowserCorrectionReachesTheDatabaseWithItsReason" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="9" testName="BrowserCorrection_ReachesTheDatabaseWithItsReason" outcome="Failed" /></Results></TestRun>'

expect_snapshot() {
  local name="$1" want="$2" root="$3" got=0
  CADENCE_GXP_SNAPSHOT=1 bash "$gate" "$root" >/dev/null 2>&1 || got=$?
  if [ "$got" -ne "$want" ]; then
    echo "FAIL: $name: exit $got, expected $want"
    failures=$((failures + 1))
  else
    echo "ok: $name"
  fi
}

expect "TestResults/gxp passes when database TRX and *.database.txt exist (ignoring unit skips)" 0 "$(new_gxp_tree gxp_pass "$gxp_integration_pass" "$gxp_e2e_pass" "$gxp_db_txt" "$gxp_unit_skip")"
expect "TestResults/gxp ignores opt-in benchmark and browser skips by DisplayName" 0 "$(new_gxp_tree gxp_optin "$gxp_integration_optin" "$gxp_e2e_pass" "$gxp_db_txt" "$gxp_unit_skip")"
expect "TestResults/gxp fails on a skipped database test" 1 "$(new_gxp_tree gxp_skip "$gxp_integration_skip" "$gxp_e2e_pass" "$gxp_db_txt")"
expect "TestResults/gxp fails when *.database.txt is missing" 1 "$(new_gxp_tree gxp_no_db "$gxp_integration_pass" "$gxp_e2e_pass" "")"
expect "TestResults/gxp fails when Cadence.E2ETests.dll TRX is missing" 1 "$(new_gxp_tree gxp_no_e2e "$gxp_integration_pass" "" "$gxp_db_txt")"

expect_snapshot "snapshot fails when browser correction TRX is NotExecuted and no browser shard TRX passed" 1 "$(new_gxp_tree gxp_snap_no_browser "$gxp_integration_optin" "$gxp_e2e_pass" "$gxp_db_txt")"
expect_snapshot "snapshot fails when browser correction TRX is completely absent" 1 "$(new_gxp_tree gxp_snap_absent_browser "$gxp_integration_pass" "$gxp_e2e_pass" "$gxp_db_txt")"

snap_with_browser="$(new_gxp_tree gxp_snap_pass "$gxp_integration_optin" "$gxp_e2e_pass" "$gxp_db_txt")"
mkdir -p "$snap_with_browser/TestResults/gxp/browser"
printf '%s\n' "$gxp_browser_pass" > "$snap_with_browser/TestResults/gxp/browser/gxp_browser.trx"
expect_snapshot "snapshot passes when browser shard TRX records Passed alongside dotnet shard NotExecuted" 0 "$snap_with_browser"

snap_with_failed_browser="$(new_gxp_tree gxp_snap_fail "$gxp_integration_optin" "$gxp_e2e_pass" "$gxp_db_txt")"
mkdir -p "$snap_with_failed_browser/TestResults/gxp/browser"
printf '%s\n' "$gxp_browser_fail" > "$snap_with_failed_browser/TestResults/gxp/browser/gxp_browser.trx"
expect_snapshot "snapshot fails when browser shard TRX records Failed" 1 "$snap_with_failed_browser"

# Dynamic discovery via Cadence.slnx + <CadenceTestTier>Integration</CadenceTestTier>:
# adding a per-product integration project must fail closed when its TRX is missing and pass when present.
dyn_root="$work/dynamic_product_integration"
mkdir -p "$dyn_root/tests/Cadence.IntegrationTests" "$dyn_root/tests/Cadence.E2ETests" "$dyn_root/products/beacon/tests/Cadence.Products.Beacon.IntegrationTests" "$dyn_root/TestResults/gxp"
cat > "$dyn_root/Cadence.slnx" <<'EOF'
<Solution>
  <Folder Name="/Tests/">
    <Project Path="tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj" />
    <Project Path="tests/Cadence.E2ETests/Cadence.E2ETests.csproj" />
  </Folder>
  <Folder Name="/products/beacon/tests/">
    <Project Path="products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/Cadence.Products.Beacon.IntegrationTests.csproj" />
  </Folder>
</Solution>
EOF
printf '<Project><PropertyGroup><IsTestProject>true</IsTestProject><CadenceTestTier>Integration</CadenceTestTier></PropertyGroup></Project>\n' > "$dyn_root/tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj"
printf '<Project><PropertyGroup><IsTestProject>true</IsTestProject><CadenceTestTier>E2E</CadenceTestTier></PropertyGroup></Project>\n' > "$dyn_root/tests/Cadence.E2ETests/Cadence.E2ETests.csproj"
printf '<Project><PropertyGroup><IsTestProject>true</IsTestProject><CadenceTestTier>Integration</CadenceTestTier></PropertyGroup></Project>\n' > "$dyn_root/products/beacon/tests/Cadence.Products.Beacon.IntegrationTests/Cadence.Products.Beacon.IntegrationTests.csproj"
printf '%s\n' "$gxp_integration_pass" > "$dyn_root/TestResults/gxp/gxp_integration.trx"
printf '%s\n' "$gxp_e2e_pass" > "$dyn_root/TestResults/gxp/gxp_e2e.trx"
printf '%s\n' "$gxp_db_txt" > "$dyn_root/TestResults/gxp/kernel.database.txt"
expect "dynamic Cadence.slnx discovery fails closed when per-product integration TRX is missing" 1 "$dyn_root"

gxp_beacon_pass='<TestRun><TestDefinitions><UnitTest id="10"><TestMethod codeBase="/bin/Cadence.Products.Beacon.IntegrationTests.dll" className="Beacon" name="RlsPasses" /></UnitTest></TestDefinitions><Results><UnitTestResult testId="10" testName="Beacon.RlsPasses" outcome="Passed" /></Results></TestRun>'
printf '%s\n' "$gxp_beacon_pass" > "$dyn_root/TestResults/gxp/gxp_beacon_integration.trx"
expect "dynamic Cadence.slnx discovery passes when per-product integration TRX is present" 0 "$dyn_root"

# Multi-shard aggregation and shard-completeness regression cases:
new_sharded_gxp_tree() {
  local root="$work/$1"
  mkdir -p "$root/TestResults/gxp"
  printf '%s\n' "$gxp_integration_pass" > "$root/TestResults/gxp/gxp_integration_0_cadence_integrationtests.trx"
  printf '%s\n' "$gxp_integration_pass" > "$root/TestResults/gxp/gxp_integration_1_cadence_integrationtests.trx"
  printf '%s\n' "$gxp_integration_pass" > "$root/TestResults/gxp/gxp_integration_2_cadence_integrationtests.trx"
  printf '%s\n' "$gxp_e2e_pass" > "$root/TestResults/gxp/gxp_e2e_cadence_e2etests.trx"
  printf '%s\n' "$gxp_db_txt" > "$root/TestResults/gxp/integration-0.kernel.database.txt"
  printf '%s\n' "$gxp_db_txt" > "$root/TestResults/gxp/e2e.kernel.database.txt"

  cat > "$root/TestResults/gxp/shard-e2e.manifest.txt" <<'EOF'
shard=e2e
total_integration_shards=3
project_count=1
project=tests/Cadence.E2ETests/Cadence.E2ETests.csproj
EOF

  for idx in 0 1 2; do
    cat > "$root/TestResults/gxp/shard-integration-${idx}.manifest.txt" <<EOF
shard=integration-${idx}
total_integration_shards=3
discovered_count=3
assigned_count=1
discovered=tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj|Cadence.IntegrationTests.Suite0Tests
discovered=tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj|Cadence.IntegrationTests.Suite1Tests
discovered=tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj|Cadence.IntegrationTests.Suite2Tests
assigned=tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj|Cadence.IntegrationTests.Suite${idx}Tests
EOF
  done
  echo "$root"
}

sharded_pass="$(new_sharded_gxp_tree sharded_pass)"
expect "multi-shard TestResults/gxp passes when all 4 shard manifests are complete and disjoint" 0 "$sharded_pass"

sharded_missing_int="$(new_sharded_gxp_tree sharded_missing_int)"
rm -f "$sharded_missing_int/TestResults/gxp/shard-integration-2.manifest.txt"
expect "multi-shard TestResults/gxp fails when an integration shard manifest is missing" 1 "$sharded_missing_int"

sharded_missing_e2e="$(new_sharded_gxp_tree sharded_missing_e2e)"
rm -f "$sharded_missing_e2e/TestResults/gxp/shard-e2e.manifest.txt"
expect "multi-shard TestResults/gxp fails when the e2e shard manifest is missing" 1 "$sharded_missing_e2e"

sharded_dup="$(new_sharded_gxp_tree sharded_dup)"
sed -i 's/Suite2Tests$/Suite1Tests/' "$sharded_dup/TestResults/gxp/shard-integration-2.manifest.txt"
expect "multi-shard TestResults/gxp fails when a class is duplicated across shards" 1 "$sharded_dup"

sharded_omitted="$(new_sharded_gxp_tree sharded_omitted)"
grep -v '^assigned=' "$sharded_omitted/TestResults/gxp/shard-integration-2.manifest.txt" > "$sharded_omitted/TestResults/gxp/shard-integration-2.manifest.txt.tmp"
mv "$sharded_omitted/TestResults/gxp/shard-integration-2.manifest.txt.tmp" "$sharded_omitted/TestResults/gxp/shard-integration-2.manifest.txt"
expect "multi-shard TestResults/gxp fails when a discovered class is omitted from shard assignments" 1 "$sharded_omitted"

if [ "$failures" -ne 0 ]; then
  echo "$failures gate case(s) failed"
  exit 1
fi
echo "All database-test gate cases behaved as expected."

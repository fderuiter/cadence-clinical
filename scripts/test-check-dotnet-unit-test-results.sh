#!/bin/bash
# Self-test for scripts/check-dotnet-unit-test-results.sh.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
checker="$repo_root/scripts/check-dotnet-unit-test-results.sh"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

write_trx() {
  local dir="$1"
  local file="$2"
  local assembly="$3"
  local outcome="$4"
  cat > "$dir/$file" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<TestRun>
  <Results>
    <UnitTestResult testName="${assembly}.SampleTest" outcome="${outcome}" />
  </Results>
  <TestDefinitions>
    <UnitTest name="${assembly}.SampleTest" storage="/work/${assembly}" />
  </TestDefinitions>
</TestRun>
EOF
}

# Case 1: All 4 required assemblies present and passing -> must succeed.
case1="$tmp/all_pass"
mkdir -p "$case1"
write_trx "$case1" "gxp_unit.trx" "Cadence.UnitTests.dll" "Passed"
write_trx "$case1" "gxp_arch.trx" "Cadence.ArchitectureTests.dll" "Passed"
write_trx "$case1" "gxp_arch_mod.trx" "Cadence.Architecture.Tests.dll" "Passed"
write_trx "$case1" "gxp_kernel_consumer.trx" "Cadence.Kernel.ConsumerTests.dll" "Passed"
bash "$checker" "$case1" >/dev/null

# Case 2: Missing one required assembly -> must fail.
case2="$tmp/missing_consumer"
mkdir -p "$case2"
write_trx "$case2" "gxp_unit.trx" "Cadence.UnitTests.dll" "Passed"
write_trx "$case2" "gxp_arch.trx" "Cadence.ArchitectureTests.dll" "Passed"
write_trx "$case2" "gxp_arch_mod.trx" "Cadence.Architecture.Tests.dll" "Passed"
if bash "$checker" "$case2" >/dev/null 2>&1; then
  echo "::error::Expected check-dotnet-unit-test-results.sh to fail when Cadence.Kernel.ConsumerTests.dll TRX is missing."
  exit 1
fi

# Case 3: One assembly has a failing outcome -> must fail.
case3="$tmp/failing_test"
mkdir -p "$case3"
write_trx "$case3" "gxp_unit.trx" "Cadence.UnitTests.dll" "Failed"
write_trx "$case3" "gxp_arch.trx" "Cadence.ArchitectureTests.dll" "Passed"
write_trx "$case3" "gxp_arch_mod.trx" "Cadence.Architecture.Tests.dll" "Passed"
write_trx "$case3" "gxp_kernel_consumer.trx" "Cadence.Kernel.ConsumerTests.dll" "Passed"
if bash "$checker" "$case3" >/dev/null 2>&1; then
  echo "::error::Expected check-dotnet-unit-test-results.sh to fail when a test outcome is Failed."
  exit 1
fi

# Case 4: Empty directory -> must fail.
case4="$tmp/empty"
mkdir -p "$case4"
if bash "$checker" "$case4" >/dev/null 2>&1; then
  echo "::error::Expected check-dotnet-unit-test-results.sh to fail on an empty directory."
  exit 1
fi

echo "check-dotnet-unit-test-results.sh self-test passed."

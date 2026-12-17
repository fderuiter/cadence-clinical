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

# Discover all required assemblies dynamically from Cadence.slnx.
required_assemblies=()
while IFS= read -r line; do
  if [ -n "$line" ]; then
    required_assemblies+=("$line")
  fi
done < <(bash "$repo_root/scripts/discover-dotnet-test-projects.sh" unit --format=assembly --root="$repo_root")

if [ "${#required_assemblies[@]}" -lt 4 ]; then
  echo "::error::Expected at least 4 discovered unit/architecture assemblies, found ${#required_assemblies[@]}."
  exit 1
fi

# Case 1: All discovered required assemblies present and passing -> must succeed.
case1="$tmp/all_pass"
mkdir -p "$case1"
for i in "${!required_assemblies[@]}"; do
  write_trx "$case1" "gxp_${i}.trx" "${required_assemblies[$i]}" "Passed"
done
bash "$checker" "$case1" >/dev/null

# Case 2: Missing one required assembly -> must fail.
case2="$tmp/missing_last"
mkdir -p "$case2"
for ((i = 0; i < ${#required_assemblies[@]} - 1; i++)); do
  write_trx "$case2" "gxp_${i}.trx" "${required_assemblies[$i]}" "Passed"
done
if bash "$checker" "$case2" >/dev/null 2>&1; then
  echo "::error::Expected check-dotnet-unit-test-results.sh to fail when ${required_assemblies[-1]} TRX is missing."
  exit 1
fi

# Case 3: One assembly has a failing outcome -> must fail.
case3="$tmp/failing_test"
mkdir -p "$case3"
for i in "${!required_assemblies[@]}"; do
  outcome="Passed"
  if [ "$i" -eq 0 ]; then
    outcome="Failed"
  fi
  write_trx "$case3" "gxp_${i}.trx" "${required_assemblies[$i]}" "$outcome"
done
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

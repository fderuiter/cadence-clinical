#!/usr/bin/env bash
set -euo pipefail

FAILED=0
SUMMARY_ROWS=()

if [ "$EVENT_NAME" = "workflow_dispatch" ]; then
  echo "Manual dispatch requested for target='${DISPATCH_TARGET:-all}' on ref='${REF_NAME}'"
  case "$REF_NAME" in
    refs/heads/main|refs/heads/release/*|refs/tags/v*|refs/tags/qualification-v*) ;;
    *)
      echo "::error::Manual workflow_dispatch is restricted to refs/heads/main, refs/heads/release/*, refs/tags/v*, and refs/tags/qualification-v* (got '$REF_NAME')."
      exit 1
      ;;
  esac
fi

if [ "$EVENT_NAME" = "pull_request" ] || [ "$EVENT_NAME" = "merge_group" ]; then
  echo "classify: ${CLASSIFY_RESULT:-<empty>} (dotnet=${CLASSIFY_DOTNET:-false}, frontend=${CLASSIFY_FRONTEND:-false}, docs=${CLASSIFY_DOCS:-false}, ci_pipeline=${CLASSIFY_CI_PIPELINE:-false}, workflows=${CLASSIFY_WORKFLOWS:-false}, container_scan=${CLASSIFY_CONTAINER_SCAN:-false})"
  if [ "${CLASSIFY_RESULT:-}" != "success" ]; then
    echo "::error::Change classification job 'classify' did not succeed on $EVENT_NAME (result: ${CLASSIFY_RESULT:-<empty>})."
    FAILED=1
    SUMMARY_ROWS+=("| \`classify\` | required | \`${CLASSIFY_RESULT:-<empty>}\` | FAIL |")
  else
    SUMMARY_ROWS+=("| \`classify\` | required | \`${CLASSIFY_RESULT}\` | PASS |")
  fi
fi

check_required() {
  local job="$1"
  local result="$2"
  echo "$job: $result"
  if [ "$result" != "success" ]; then
    echo "::error::Required validation job '$job' did not succeed (result: $result)."
    FAILED=1
    SUMMARY_ROWS+=("| \`$job\` | required | \`${result:-<empty>}\` | FAIL |")
  else
    SUMMARY_ROWS+=("| \`$job\` | required | \`$result\` | PASS |")
  fi
}

check_conditional() {
  local job="$1"
  local result="$2"
  local expected_run="$3"
  local job_failed=0
  echo "$job: $result (expected_run=$expected_run)"
  if [ "$EVENT_NAME" = "pull_request" ] || [ "$EVENT_NAME" = "merge_group" ]; then
    if [ "$expected_run" = "true" ]; then
      if [ "$result" != "success" ]; then
        echo "::error::Conditional validation job '$job' was expected to run on $EVENT_NAME but did not succeed (result: $result)."
        FAILED=1
        job_failed=1
      fi
    elif [ "$result" != "success" ] && [ "$result" != "skipped" ]; then
      echo "::error::Conditional validation job '$job' failed or cancelled (result: $result)."
      FAILED=1
      job_failed=1
    fi
    if [ "$job_failed" -ne 0 ]; then
      SUMMARY_ROWS+=("| \`$job\` | conditional (expected=\`$expected_run\`) | \`${result:-<empty>}\` | FAIL |")
    else
      SUMMARY_ROWS+=("| \`$job\` | conditional (expected=\`$expected_run\`) | \`$result\` | PASS |")
    fi
  else
    if [ "$result" != "success" ]; then
      echo "::error::Validation job '$job' did not succeed on $EVENT_NAME (result: $result)."
      FAILED=1
      SUMMARY_ROWS+=("| \`$job\` | required ($EVENT_NAME) | \`${result:-<empty>}\` | FAIL |")
    else
      SUMMARY_ROWS+=("| \`$job\` | required ($EVENT_NAME) | \`$result\` | PASS |")
    fi
  fi
}

EXPECT_DOTNET_BUILD="false"
if [ "${CLASSIFY_DOTNET:-}" = "true" ] || [ "${CLASSIFY_FRONTEND:-}" = "true" ] || [ "${CLASSIFY_CI_PIPELINE:-}" = "true" ] || [ "${CLASSIFY_WORKFLOWS:-}" = "true" ]; then
  EXPECT_DOTNET_BUILD="true"
fi

EXPECT_DOTNET_UNIT="false"
if [ "${CLASSIFY_DOTNET:-}" = "true" ] || [ "${CLASSIFY_CI_PIPELINE:-}" = "true" ] || [ "${CLASSIFY_WORKFLOWS:-}" = "true" ]; then
  EXPECT_DOTNET_UNIT="true"
fi

EXPECT_DOTNET_POSTGRES="false"
if [ "${CLASSIFY_DOTNET:-}" = "true" ] || [ "${CLASSIFY_CI_PIPELINE:-}" = "true" ]; then
  EXPECT_DOTNET_POSTGRES="true"
fi

EXPECT_FRONTEND="false"
if [ "${CLASSIFY_FRONTEND:-}" = "true" ] || [ "${CLASSIFY_CI_PIPELINE:-}" = "true" ]; then
  EXPECT_FRONTEND="true"
fi

EXPECT_DOCS="false"
if [ "${CLASSIFY_DOCS:-}" = "true" ] || [ "${CLASSIFY_FRONTEND:-}" = "true" ] || [ "${CLASSIFY_CI_PIPELINE:-}" = "true" ]; then
  EXPECT_DOCS="true"
fi

EXPECT_E2E_LIVE="false"
if [ "${CLASSIFY_DOTNET:-}" = "true" ] || [ "${CLASSIFY_FRONTEND:-}" = "true" ] || [ "${CLASSIFY_CI_PIPELINE:-}" = "true" ]; then
  EXPECT_E2E_LIVE="true"
fi

EXPECT_COMPLIANCE="false"
if [ "${CLASSIFY_DOTNET:-}" = "true" ] || [ "${CLASSIFY_FRONTEND:-}" = "true" ] || [ "${CLASSIFY_DOCS:-}" = "true" ] || [ "${CLASSIFY_CI_PIPELINE:-}" = "true" ] || [ "${CLASSIFY_WORKFLOWS:-}" = "true" ]; then
  EXPECT_COMPLIANCE="true"
fi

EXPECT_CONTAINERS="false"
if [ "${CLASSIFY_CONTAINER_SCAN:-}" = "true" ]; then
  EXPECT_CONTAINERS="true"
fi

EXPECT_CONTAINER_PREFLIGHT="false"
if [ "${CLASSIFY_CONTAINER_SCAN:-}" = "true" ] && [[ "${CLASSIFY_CONTAINER_MATRIX:-}" == *"docker/Dockerfile.dotnet"* ]]; then
  EXPECT_CONTAINER_PREFLIGHT="true"
fi

check_required "static-and-lint" "$STATIC_AND_LINT_RESULT"
check_required "repo-quality" "$REPO_QUALITY_RESULT"
check_required "native-aot-build" "$NATIVE_AOT_BUILD_RESULT"
check_required "security" "$SECURITY_RESULT"

check_conditional "dotnet-build" "$DOTNET_BUILD_RESULT" "$EXPECT_DOTNET_BUILD"
check_conditional "dotnet-quality" "$DOTNET_QUALITY_RESULT" "$EXPECT_DOTNET_UNIT"
check_conditional "docs-build" "$DOCS_BUILD_RESULT" "$EXPECT_DOCS"
check_conditional "unit-tests" "$UNIT_TESTS_RESULT" "$EXPECT_FRONTEND"
check_conditional "dotnet-test-unit" "$DOTNET_TEST_UNIT_RESULT" "$EXPECT_DOTNET_UNIT"
check_conditional "dotnet-test-postgres-shard" "$DOTNET_TEST_POSTGRES_SHARD_RESULT" "$EXPECT_DOTNET_POSTGRES"
check_conditional "dotnet-test-postgres" "$DOTNET_TEST_POSTGRES_RESULT" "$EXPECT_DOTNET_POSTGRES"
check_conditional "e2e-static-a11y" "$E2E_STATIC_A11Y_RESULT" "$EXPECT_DOCS"
check_conditional "e2e-live-stack" "$E2E_LIVE_STACK_RESULT" "$EXPECT_E2E_LIVE"
check_conditional "compliance" "$COMPLIANCE_RESULT" "$EXPECT_COMPLIANCE"
check_conditional "container-security-preflight" "$CONTAINER_SECURITY_PREFLIGHT_RESULT" "$EXPECT_CONTAINER_PREFLIGHT"
check_conditional "container-security" "$CONTAINER_SECURITY_RESULT" "$EXPECT_CONTAINERS"

if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
  GATE_STATUS="PASS"
  if [ "$FAILED" -ne 0 ]; then
    GATE_STATUS="FAIL"
  fi
  {
    echo "## CI Gate Summary"
    echo ""
    echo "- **Event:** \`${EVENT_NAME}\`"
    echo "- **Ref:** \`${REF_NAME}\`"
    echo "- **Gate:** **${GATE_STATUS}**"
    if [ "$EVENT_NAME" = "pull_request" ] || [ "$EVENT_NAME" = "merge_group" ]; then
      echo "- **Domains:** \`dotnet=${CLASSIFY_DOTNET:-false}\`, \`frontend=${CLASSIFY_FRONTEND:-false}\`, \`docs=${CLASSIFY_DOCS:-false}\`, \`ci_pipeline=${CLASSIFY_CI_PIPELINE:-false}\`, \`workflows=${CLASSIFY_WORKFLOWS:-false}\`, \`container_scan=${CLASSIFY_CONTAINER_SCAN:-false}\`"
    fi
    echo ""
    echo "| Job | Mode | Result | Gate |"
    echo "| :--- | :--- | :--- | :--- |"
    for row in "${SUMMARY_ROWS[@]}"; do
      echo "$row"
    done
  } >> "$GITHUB_STEP_SUMMARY"
fi

if [ "$FAILED" -ne 0 ]; then
  exit 1
fi

#!/usr/bin/env bash
# Timed EU Annex 11 disaster recovery rehearsal (CORE-NFR-704, CORE-NFR-705, CORE-NFR-710, PLAT-NFR-703, PLAT-NFR-704).
# Executes live PostgreSQL 18 zero-RPO fault-injection, consistent backup capture, isolated
# candidate restore reconciliation, monotonic epoch write-authority fencing, and critical-boundary
# readiness requalification, enforces RTO < 60 minutes (3600s), and writes SHA-256 verified
# JSON + Markdown evidence into tmp_etmf/annex11-recovery-rehearsal/.
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

REHEARSAL_KIND="${REHEARSAL_KIND:-pre-release}"
EXPECTED_POSTGRES_IMAGE="${EXPECTED_POSTGRES_IMAGE:-postgres:18-alpine@sha256:10a5c69a83035ab5239f5620d708520e8b28f5aa1f2b20143e6024532edadfb5}"
OUTPUT_DIR="${OUTPUT_DIR:-tmp_etmf/annex11-recovery-rehearsal}"
MAX_RTO_SECONDS="${MAX_RTO_SECONDS:-3600}"
SKIP_BUILD="${SKIP_BUILD:-0}"
COMMIT_SHA="${COMMIT_SHA:-$(git rev-parse HEAD)}"
GIT_REF="${GIT_REF:-$(git rev-parse --abbrev-ref HEAD)}"
WORKFLOW_RUN_ID="${WORKFLOW_RUN_ID:-local}"
TRIGGER_EVENT="${TRIGGER_EVENT:-manual}"

if [ -z "${CADENCE_TEST_POSTGRES:-}" ]; then
  echo "::error::CADENCE_TEST_POSTGRES must be set to a live PostgreSQL 18 connection string before running the Annex 11 recovery rehearsal." >&2
  exit 1
fi

if ! [[ "$MAX_RTO_SECONDS" =~ ^[0-9]+$ ]] || [ "$MAX_RTO_SECONDS" -le 0 ]; then
  echo "::error::MAX_RTO_SECONDS must be a positive integer (got '$MAX_RTO_SECONDS')." >&2
  exit 1
fi

rm -rf "$OUTPUT_DIR"
mkdir -p "$OUTPUT_DIR"

if [ "$SKIP_BUILD" != "1" ]; then
  echo "Building Cadence.IntegrationTests (Release) prior to starting the Annex 11 RTO clock..."
  dotnet build tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj \
    --configuration Release \
    --no-restore
fi

echo "Starting timed Annex 11 recovery rehearsal (kind=${REHEARSAL_KIND}, max_rto_seconds=${MAX_RTO_SECONDS})..."
STARTED_AT_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
START_EPOCH="$(date -u +%s)"

TEST_EXIT_CODE=0
CADENCE_TEST_EVIDENCE_DIR="${ROOT_DIR}/${OUTPUT_DIR}" \
  dotnet test tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj \
    --configuration Release \
    --no-build \
    --filter "FullyQualifiedName~KernelRecoveryPostgresTests|FullyQualifiedName~KernelRecoveryZeroRpoPostgresTests|FullyQualifiedName~MultiSchemaRecoveryQualificationPostgresTests" \
    --results-directory "$OUTPUT_DIR" \
    --logger "trx;LogFilePrefix=annex11-recovery" \
    || TEST_EXIT_CODE=$?

END_EPOCH="$(date -u +%s)"
COMPLETED_AT_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
ELAPSED_SECONDS=$((END_EPOCH - START_EPOCH))

# Parse TRX execution results so skipped/unexecuted PostgreSQL tests can never produce a green rehearsal.
TRX_FILES=()
while IFS= read -r file; do
  [ -n "$file" ] && TRX_FILES+=("$file")
done < <(find "$OUTPUT_DIR" -maxdepth 1 -type f -name '*.trx' | sort)

PASSED_COUNT=0
FAILED_COUNT=0
NOT_EXECUTED_COUNT=0

if [ "${#TRX_FILES[@]}" -gt 0 ]; then
  while IFS= read -r line; do
    [ -z "$line" ] && continue
    if printf '%s\n' "$line" | grep -q 'outcome="Passed"'; then
      PASSED_COUNT=$((PASSED_COUNT + 1))
    elif printf '%s\n' "$line" | grep -q 'outcome="NotExecuted"'; then
      NOT_EXECUTED_COUNT=$((NOT_EXECUTED_COUNT + 1))
    elif printf '%s\n' "$line" | grep -Eq 'outcome="(Failed|Error|Timeout|Aborted|Disconnected)"'; then
      FAILED_COUNT=$((FAILED_COUNT + 1))
    fi
  done < <(awk '{ gsub(/<UnitTestResult/, "\n<UnitTestResult"); gsub(/>/, ">\n"); print }' "${TRX_FILES[@]}" 2>/dev/null | grep -F '<UnitTestResult' || true)
fi

# Verify PostgreSQL 18 server version from fixture evidence files.
PG_SERVER_VERSION="unknown"
PG_VERSION_VERIFIED="false"
DB_EVIDENCE_FILES=()
while IFS= read -r file; do
  [ -n "$file" ] && DB_EVIDENCE_FILES+=("$file")
done < <(find "$OUTPUT_DIR" -maxdepth 1 -type f -name '*.database.txt' | sort)

if [ "${#DB_EVIDENCE_FILES[@]}" -gt 0 ]; then
  MATCHED_VERSION="$(grep -h '^server_version=' "${DB_EVIDENCE_FILES[@]}" 2>/dev/null | head -n 1 | cut -d= -f2- || true)"
  if [ -n "$MATCHED_VERSION" ]; then
    PG_SERVER_VERSION="$MATCHED_VERSION"
    if [[ "$PG_SERVER_VERSION" == 18.* ]]; then
      PG_VERSION_VERIFIED="true"
    fi
  fi
fi

WITHIN_RTO="false"
if [ "$ELAPSED_SECONDS" -lt "$MAX_RTO_SECONDS" ]; then
  WITHIN_RTO="true"
fi

TESTS_VERIFIED="false"
if [ "$TEST_EXIT_CODE" -eq 0 ] && [ "${#TRX_FILES[@]}" -gt 0 ] && [ "$PASSED_COUNT" -gt 0 ] && [ "$FAILED_COUNT" -eq 0 ] && [ "$NOT_EXECUTED_COUNT" -eq 0 ]; then
  TESTS_VERIFIED="true"
fi

# Verify machine-readable durable product write-receipt reconciliation evidence emitted by MultiSchemaRecoveryQualificationPostgresTests.
RECEIPT_EVIDENCE_FILE="${OUTPUT_DIR}/product-write-receipt-reconciliation.json"
RECEIPT_RECONCILIATION_VERIFIED="false"
VERIFIED_PRODUCT_RECEIPTS=0
UNMATCHED_PRODUCT_RECEIPTS=0
HOST_RECONCILIATION_VERIFIED="false"
CLI_RECONCILIATION_VERIFIED="false"
ALLOCATE_BLINDING_VERIFIED="false"
GOVERNED_FENCED_TABLES_COUNT=0

if [ -f "$RECEIPT_EVIDENCE_FILE" ]; then
  VERIFIED_PRODUCT_RECEIPTS="$(jq -r '.verified_product_receipts // 0' "$RECEIPT_EVIDENCE_FILE")"
  UNMATCHED_PRODUCT_RECEIPTS="$(jq -r '.unmatched_product_receipts // -1' "$RECEIPT_EVIDENCE_FILE")"
  HOST_RECONCILIATION_VERIFIED="$(jq -r '.host_reconciliation_verified // false' "$RECEIPT_EVIDENCE_FILE")"
  CLI_RECONCILIATION_VERIFIED="$(jq -r '.cli_reconciliation_verified // false' "$RECEIPT_EVIDENCE_FILE")"
  ALLOCATE_BLINDING_VERIFIED="$(jq -r '.allocate_blinding_verified // false' "$RECEIPT_EVIDENCE_FILE")"
  GOVERNED_FENCED_TABLES_COUNT="$(jq -r '.governed_fenced_tables_count // 0' "$RECEIPT_EVIDENCE_FILE")"

  if [ "$VERIFIED_PRODUCT_RECEIPTS" -gt 0 ] \
    && [ "$UNMATCHED_PRODUCT_RECEIPTS" -eq 0 ] \
    && [ "$HOST_RECONCILIATION_VERIFIED" = "true" ] \
    && [ "$CLI_RECONCILIATION_VERIFIED" = "true" ] \
    && [ "$ALLOCATE_BLINDING_VERIFIED" = "true" ]; then
    RECEIPT_RECONCILIATION_VERIFIED="true"
  fi
fi

RPO_ZERO_VERIFIED="false"
RECONCILIATION_VERIFIED="false"
if [ "$TESTS_VERIFIED" = "true" ] && [ "$RECEIPT_RECONCILIATION_VERIFIED" = "true" ]; then
  RPO_ZERO_VERIFIED="true"
  RECONCILIATION_VERIFIED="true"
fi

OVERALL_STATUS="failed"
if [ "$TESTS_VERIFIED" = "true" ] && [ "$RECEIPT_RECONCILIATION_VERIFIED" = "true" ] && [ "$PG_VERSION_VERIFIED" = "true" ] && [ "$WITHIN_RTO" = "true" ]; then
  OVERALL_STATUS="passed"
fi

JSON_REPORT="${OUTPUT_DIR}/annex11-recovery-rehearsal.json"
MD_REPORT="${OUTPUT_DIR}/annex11-recovery-rehearsal.md"

jq -n \
  --arg schema_version "1.0" \
  --arg rehearsal_kind "$REHEARSAL_KIND" \
  --arg status "$OVERALL_STATUS" \
  --arg commit_sha "$COMMIT_SHA" \
  --arg git_ref "$GIT_REF" \
  --arg workflow_run_id "$WORKFLOW_RUN_ID" \
  --arg trigger_event "$TRIGGER_EVENT" \
  --arg postgres_image "$EXPECTED_POSTGRES_IMAGE" \
  --arg postgres_server_version "$PG_SERVER_VERSION" \
  --arg started_at_utc "$STARTED_AT_UTC" \
  --arg completed_at_utc "$COMPLETED_AT_UTC" \
  --argjson elapsed_seconds "$ELAPSED_SECONDS" \
  --argjson max_rto_seconds "$MAX_RTO_SECONDS" \
  --argjson within_rto "$WITHIN_RTO" \
  --argjson postgres_version_verified "$PG_VERSION_VERIFIED" \
  --argjson rpo_zero_verified "$RPO_ZERO_VERIFIED" \
  --argjson reconciliation_verified "$RECONCILIATION_VERIFIED" \
  --argjson epoch_fencing_verified "$TESTS_VERIFIED" \
  --argjson critical_boundary_requalification_verified "$TESTS_VERIFIED" \
  --argjson receipt_reconciliation_verified "$RECEIPT_RECONCILIATION_VERIFIED" \
  --argjson verified_product_receipts "$VERIFIED_PRODUCT_RECEIPTS" \
  --argjson unmatched_product_receipts "$UNMATCHED_PRODUCT_RECEIPTS" \
  --argjson host_reconciliation_verified "$HOST_RECONCILIATION_VERIFIED" \
  --argjson cli_reconciliation_verified "$CLI_RECONCILIATION_VERIFIED" \
  --argjson allocate_blinding_verified "$ALLOCATE_BLINDING_VERIFIED" \
  --argjson governed_fenced_tables_count "$GOVERNED_FENCED_TABLES_COUNT" \
  --argjson passed_count "$PASSED_COUNT" \
  --argjson failed_count "$FAILED_COUNT" \
  --argjson not_executed_count "$NOT_EXECUTED_COUNT" \
  --argjson test_exit_code "$TEST_EXIT_CODE" \
  '{
    schema_version: $schema_version,
    rehearsal_kind: $rehearsal_kind,
    status: $status,
    requirements: [
      "CORE-FEAT-753",
      "CORE-FEAT-754",
      "CORE-FEAT-755",
      "CORE-NFR-704",
      "CORE-NFR-705",
      "CORE-NFR-710",
      "PLAT-NFR-703",
      "PLAT-NFR-704"
    ],
    commit_sha: $commit_sha,
    git_ref: $git_ref,
    workflow_run_id: $workflow_run_id,
    trigger_event: $trigger_event,
    postgres_image: $postgres_image,
    postgres_server_version: $postgres_server_version,
    postgres_version_verified: $postgres_version_verified,
    timing: {
      started_at_utc: $started_at_utc,
      completed_at_utc: $completed_at_utc,
      elapsed_seconds: $elapsed_seconds,
      max_rto_seconds: $max_rto_seconds,
      within_rto: $within_rto
    },
    verification: {
      rpo_zero_verified: $rpo_zero_verified,
      reconciliation_verified: $reconciliation_verified,
      receipt_reconciliation_verified: $receipt_reconciliation_verified,
      epoch_fencing_verified: $epoch_fencing_verified,
      critical_boundary_requalification_verified: $critical_boundary_requalification_verified
    },
    product_write_receipt_reconciliation: {
      verified: $receipt_reconciliation_verified,
      verified_product_receipts: $verified_product_receipts,
      unmatched_product_receipts: $unmatched_product_receipts,
      host_reconciliation_verified: $host_reconciliation_verified,
      cli_reconciliation_verified: $cli_reconciliation_verified,
      allocate_blinding_verified: $allocate_blinding_verified,
      governed_fenced_tables_count: $governed_fenced_tables_count
    },
    tests: {
      exit_code: $test_exit_code,
      passed: $passed_count,
      failed: $failed_count,
      not_executed: $not_executed_count,
      suites: [
        "KernelRecoveryPostgresTests",
        "KernelRecoveryZeroRpoPostgresTests",
        "MultiSchemaRecoveryQualificationPostgresTests"
      ]
    }
  }' > "$JSON_REPORT"

cat > "$MD_REPORT" <<EOF
# EU Annex 11 Timed Recovery Rehearsal Evidence

- **Status:** \`${OVERALL_STATUS}\`
- **Rehearsal Kind:** \`${REHEARSAL_KIND}\`
- **Requirements Covered:** \`CORE-FEAT-753\`, \`CORE-FEAT-754\`, \`CORE-FEAT-755\`, \`CORE-NFR-704\`, \`CORE-NFR-705\`, \`CORE-NFR-710\`, \`PLAT-NFR-703\`, \`PLAT-NFR-704\`
- **Commit SHA:** \`${COMMIT_SHA}\`
- **Git Ref:** \`${GIT_REF}\`
- **Workflow Run ID:** \`${WORKFLOW_RUN_ID}\` (\`${TRIGGER_EVENT}\`)
- **Pinned PostgreSQL 18 Image:** \`${EXPECTED_POSTGRES_IMAGE}\`
- **Verified PostgreSQL Server Version:** \`${PG_SERVER_VERSION}\` (verified: \`${PG_VERSION_VERIFIED}\`)

## RTO & Recovery Verification Summary

| Metric | Value | Requirement |
| --- | --- | --- |
| Started (UTC) | \`${STARTED_AT_UTC}\` | Annex 11 timed exercise |
| Completed (UTC) | \`${COMPLETED_AT_UTC}\` | Annex 11 timed exercise |
| Elapsed RTO | \`${ELAPSED_SECONDS}s\` | \`< ${MAX_RTO_SECONDS}s\` (60 minutes) |
| Within RTO Threshold | \`${WITHIN_RTO}\` | \`CORE-NFR-705\`, \`PLAT-NFR-704\` |
| Zero RPO Fault-Injection Verified | \`${RPO_ZERO_VERIFIED}\` | \`PLAT-NFR-703\`, \`CORE-NFR-704\` |
| Isolated Candidate Reconciliation Verified | \`${RECONCILIATION_VERIFIED}\` | \`CORE-FEAT-754\`, \`CORE-NFR-704\` |
| Durable Product Write-Receipt Reconciliation | \`${RECEIPT_RECONCILIATION_VERIFIED}\` (\`${VERIFIED_PRODUCT_RECEIPTS}\` verified, \`${UNMATCHED_PRODUCT_RECEIPTS}\` unmatched) | \`CORE-NFR-704\` |
| Host & CLI Reconcilers / Allocate Blinding | Host: \`${HOST_RECONCILIATION_VERIFIED}\`, CLI: \`${CLI_RECONCILIATION_VERIFIED}\`, Blinding: \`${ALLOCATE_BLINDING_VERIFIED}\` | \`CORE-NFR-704\`, \`PLAT-NFR-703\` |
| Monotonic Epoch Fencing & Readiness Gate Verified | \`${TESTS_VERIFIED}\` (\`${GOVERNED_FENCED_TABLES_COUNT}\` governed tables) | \`CORE-FEAT-755\`, \`CORE-NFR-704\` |
| Executed Tests (Passed / Failed / NotExecuted) | \`${PASSED_COUNT} / ${FAILED_COUNT} / ${NOT_EXECUTED_COUNT}\` | Zero skipped PG tests |

## Qualified Test Suites

- \`KernelRecoveryPostgresTests\`: consistent PostgreSQL 18 backup capture, incomplete/unauthorized fail-closed enforcement, isolated candidate reconciliation, monotonic epoch promotion, stale-writer fencing, and readiness gate verification.
- \`KernelRecoveryZeroRpoPostgresTests\`: mid-commit \`FaultInjector\` abort recovery, post-commit crash + isolated candidate restore zero-RPO reconciliation, and stale-writer retry rejection (\`WriteAuthorityFenced\` / 409) with zero persisted mutations.
- \`MultiSchemaRecoveryQualificationPostgresTests\`: unified multi-schema write-authority fencing (\`KF001\` / HTTP 409 across \`core\`, \`kernel.product_write_receipts\`, and all 8 product schemas), durable product write-receipt enlistment & Host+CLI recovery gate (\`CORE-NFR-704\`), Part 11 / ALCOA+ create-amend-esign-export-restore reconstruction with deterministic one-byte tamper detection (\`CORE-NFR-710\`), and \`Allocate\` blinding isolation preservation.
EOF

# Remove any empty subdirectories created by test runners so subject-path globs only match regular files.
find "$OUTPUT_DIR" -mindepth 1 -type d -empty -delete

(
  cd "$OUTPUT_DIR"
  mapfile -t EVIDENCE_FILES < <(find . -maxdepth 1 -type f ! -name 'SHA256SUMS' -printf '%f\n' | LC_ALL=C sort)
  if [ "${#EVIDENCE_FILES[@]}" -eq 0 ]; then
    echo "::error::No rehearsal evidence files found in ${OUTPUT_DIR}." >&2
    exit 1
  fi
  sha256sum -- "${EVIDENCE_FILES[@]}" > SHA256SUMS
  sha256sum -c SHA256SUMS
)

cat "${OUTPUT_DIR}/SHA256SUMS"

if [ "$TESTS_VERIFIED" != "true" ]; then
  echo "::error::Annex 11 recovery qualification tests failed or were skipped (exit_code=${TEST_EXIT_CODE}, passed=${PASSED_COUNT}, failed=${FAILED_COUNT}, not_executed=${NOT_EXECUTED_COUNT})." >&2
  exit 1
fi

if [ "$RECEIPT_RECONCILIATION_VERIFIED" != "true" ]; then
  echo "::error::Durable product write-receipt reconciliation evidence failed verification (file=${RECEIPT_EVIDENCE_FILE}, verified=${VERIFIED_PRODUCT_RECEIPTS}, unmatched=${UNMATCHED_PRODUCT_RECEIPTS}, host=${HOST_RECONCILIATION_VERIFIED}, cli=${CLI_RECONCILIATION_VERIFIED}, blinding=${ALLOCATE_BLINDING_VERIFIED})." >&2
  exit 1
fi

if [ "$PG_VERSION_VERIFIED" != "true" ]; then
  echo "::error::PostgreSQL 18 fixture evidence did not record server_version=18.* matching ${EXPECTED_POSTGRES_IMAGE} (got '${PG_SERVER_VERSION}')." >&2
  exit 1
fi

if [ "$WITHIN_RTO" != "true" ]; then
  echo "::error::Annex 11 recovery rehearsal exceeded the 60-minute RTO limit (${ELAPSED_SECONDS}s >= ${MAX_RTO_SECONDS}s)." >&2
  exit 1
fi

echo "Annex 11 recovery rehearsal PASSED in ${ELAPSED_SECONDS}s (< ${MAX_RTO_SECONDS}s) against PostgreSQL ${PG_SERVER_VERSION}."

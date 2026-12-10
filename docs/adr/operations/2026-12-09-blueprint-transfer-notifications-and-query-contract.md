# ADR-OPERATIONS-20261209-blueprint-transfer-notifications-and-query-contract: Blueprint Transfer Idempotency, Redacted Notifications, and Deterministic Query Contract

- **ID:** ADR-OPERATIONS-20261209-blueprint-transfer-notifications-and-query-contract
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** operations
- **Scope:** Blueprint, Core
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2334, ADR-2449, ADR-2455, ADR-2590, ADR-2663, ADR-2814, ADR-SECURITY-20261130-fail-closed-json-scoping-guard-and-standalone-row-caps
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, Three operational and API-contract ambiguities remain open for Cadence Blueprint:

- **`BLUE-AMB-707`:** Operator transfer and time-bounded notice workflows lack explicit delivery, receipt, timeout, duplicate, resume, ordering, and replay guarantees.
- **`BLUE-AMB-715`:** Release and stewardship notifications lack recipient re-authorization, draft-metadata redaction, and replay deduplication rules.
- **`BLUE-AMB-717`:** Blueprint collection and search endpoints lack standardized deterministic sorting, cursor pagination limits, read consistency, and existence-leakage error redaction.

## 2. Decision Drivers & Constraints

- **Durable Outbox & Idempotency (`ADR-2449`, `ADR-2814`):** Asynchronous transfers and notifications must never silently drop or duplicate logical transitions after network interruption.
- **Zero Unauthorized Disclosure (`K-AUTH-4`, `ADR-2590`, `ADR-2663`):** Notices, error responses, and paginated listings must never leak draft or out-of-scope study metadata.

## 3. Options Considered

### Option 1: Best-Effort Fire-and-Forget Dispatch with Offset Pagination

- **Overview:** Dispatch transfers and alerts directly from HTTP handlers and use SQL `OFFSET`/`LIMIT` pagination without tie-breakers.
- **Pros:**
  - ✅ Minimal boilerplate.
- **Cons:**
  - ❌ Loses events on crashes, leaks draft metadata to revoked recipients, and skips or duplicates rows on tied sort keys.

### Option 2: Idempotent Outbox Delivery, Dispatch-Time Redacted Notices, and Total-Order Keyset Pagination (Selected)

- **Overview:** Route transfers and notices through the transactional outbox with idempotency keys and dispatch-time authorization checks; standardize deterministic keyset pagination and uniform error redaction on all Blueprint query APIs.
- **Pros:**
  - ✅ Guarantees at-least-once durable delivery with deterministic deduplication and zero revoked-recipient leakage.
  - ✅ Guarantees stable traversal across tied sort values and bounded response sizes.
- **Cons:**
  - ❌ Requires opaque cursor encoding and explicit tie-breaker indexes on Blueprint list queries.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Operator Transfer & Delivery Guarantees (`BLUE-AMB-707`):**
  - Every transfer command requires a caller-supplied `Idempotency-Key` and commits state + outbox message atomically (`ADR-2449`, `ADR-2814`).
  - Delivery is at-least-once with bounded exponential backoff (`ADR-2334`), explicit per-transfer timeouts, resumable checkpoint state, and terminal dead-letter feedback; identical retries return the original durable receipt, while conflicting payloads for the same key fail closed (`409`).
- **Scoped, Redacted Notifications (`BLUE-AMB-715`):**
  - Blueprint emits logical release/stewardship events containing only opaque identifiers (`studyId`, `protocolVersionId`, `eventType`)—never draft clinical content or blinded attributes.
  - The notification dispatcher re-checks recipient grants (`ADR-2455`) immediately before delivery, suppressing alerts for revoked recipients and deduplicating replays by `(logicalEventId, recipientId)`.
- **Deterministic Query, Pagination & Error Redaction (`BLUE-AMB-717`):**
  - All Blueprint list/search endpoints apply a deterministic total order by appending the canonical record `id` as final tie-breaker, enforce bounded page limits (`ADR-SECURITY-20261130-fail-closed-json-scoping-guard-and-standalone-row-caps`), and use opaque keyset cursors evaluated under read-committed snapshot isolation.
  - Denied and non-existent selectors return indistinguishable, redacted RFC 7807 responses (`ADR-2663`) so unauthorized callers cannot probe study or version existence.

## 5. Consequences & Trade-offs

- **Positive Impact:** Hardens Blueprint transfers, notifications, and API pagination against network faults, duplicates, and information-leakage probes.
- **Negative Impact / Technical Debt:** Clients using legacy offset parameters must migrate to opaque cursors.
- **Mitigation Strategy:** Enforce cursor schema and bounded page-size guards in shared Blueprint endpoint filters.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/blueprint/`, `platform/core/`.
- **Verification Plan:** Exercise interrupted transfers, duplicate delivery replays, recipient revocation prior to dispatch, tied-sort pagination traversal, and paired denied-vs-absent selector responses.

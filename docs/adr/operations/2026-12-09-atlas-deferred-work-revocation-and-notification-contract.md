# ADR-OPERATIONS-20261209-atlas-deferred-work-revocation-and-notification-contract: Atlas Deferred Work Durability, Immediate Revocation, and Scoped Notification Contract

- **ID:** ADR-OPERATIONS-20261209-atlas-deferred-work-revocation-and-notification-contract
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** operations
- **Scope:** Atlas, Core
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2334, ADR-2399, ADR-2405, ADR-2415, ADR-2449, ADR-2455, ADR-2548, ADR-2814
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2814` and `ADR-2334` establish the MassTransit EF Core transactional outbox and notification retry dispatcher, while `ADR-2405`, `ADR-2415`, and `ADR-2399` govern eTMF expiration scanning and ticket escalation deduplication. Three operational ambiguities remain open across Atlas:

- **`ATLA-AMB-706`:** Durable acceptance, finite retry budgets, terminal feedback, effect ordering, expiry, and manual recovery after partial completion.
- **`ATLA-AMB-716`:** Immediate revocation convergence, freshness during outages, paging validity, capacity, and deferred service budgets.
- **`ATLA-AMB-721`:** Shared notification delivery versus Atlas's responsibility to resolve eligible roster and review recipients from committed state with zero out-of-scope disclosure.

## 2. Decision Drivers & Constraints

- **No Silent Loss or Duplicate Clinical Side Effects (`ADR-2449`, `ADR-2814`):** Interrupted commits or lost acknowledgements must reconcile deterministically via idempotency keys and transactional outbox persistence.
- **Fail-Closed Revocation (`ADR-2455`, `ADR-2548`):** Revoked grants must stop both direct reads/paging and deferred notification/worker effects within 1 second, never falling back to stale cached entitlements during outages.

## 3. Options Considered

### Option 1: Unbounded Async Retries with Snapshot Recipient Lists

- **Overview:** Enqueue pre-expanded recipient lists and retry failed background tasks indefinitely without re-checking authorization.
- **Pros:**
  - ✅ Simpler worker handlers.
- **Cons:**
  - ❌ Delivers restricted notices to revoked staff, risks infinite retry storms, and obscures terminal failures.

### Option 2: Transactional Outbox with Bounded Retry, Dispatch-Time Scope Recheck, and Audited Recovery (Selected)

- **Overview:** Commit all Atlas deferred work into the transactional outbox with idempotency keys, finite retry/expiry bounds, dead-letter recovery, fail-closed revocation rechecks on execution and paging, and dispatch-time recipient resolution from committed state.
- **Pros:**
  - ✅ Guarantees zero unauthorized deferred disclosures and deterministic replay/recovery.
  - ✅ Enforces bounded retry budgets and explicit terminal operational feedback.
- **Cons:**
  - ❌ Adds a committed-state recipient/scope query at worker execution time.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Durable Acceptance, Retry & Manual Recovery (`ATLA-AMB-706`):**
  - Every Atlas asynchronous workflow (monitoring letters, greenlight cascades, eTMF alerts, archive jobs) persists its intent atomically with the triggering command in the transactional outbox (`ADR-2449`, `ADR-2814`), keyed by a stable `Idempotency-Key`.
  - Workers enforce finite exponential retry budgets (`ADR-2334`), explicit message expiry TTLs, per-aggregate causal ordering where required, and terminal dead-letter states surfaced to operations for audited manual replay.
- **Revocation Convergence, Outage Freshness & Paging (`ATLA-AMB-716`):**
  - Grant revocation propagates within `< 1s` (`ADR-2455`). Both paginated read endpoints and deferred workers re-evaluate current scope from committed state; if the identity/authority store is unreachable, Atlas fails closed (`503`) rather than serving stale cached grants or stale cursor pages.
- **Scoped Notification Recipient Resolution (`ATLA-AMB-721`):**
  - Atlas never embeds pre-authorized recipient lists or sensitive record bodies in outbox payloads. At dispatch time, Atlas resolves currently eligible roster and review recipients from committed state (`ADR-2415`, `ADR-2455`), suppresses any recipient whose eligibility or assignment changed, deduplicates replays to one logical notice per `(logicalEventId, recipientId)` (`ADR-2399`), and sends privacy-safe opaque references.

## 5. Consequences & Trade-offs

- **Positive Impact:** Unifies Atlas operational resilience with strict fail-closed security across synchronous and deferred paths.
- **Negative Impact / Technical Debt:** Operations dashboards must monitor dead-letter queues and provide an audited manual replay action.
- **Mitigation Strategy:** Emit structured OpenTelemetry metrics for outbox lag, retry exhaustion, and suppressed-revocation counts.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/`, `platform/core/`.
- **Verification Plan:** Replay requests after lost acknowledgements, inject faults before and after commit, revoke recipient eligibility between enqueue and dispatch, and verify one logical notice with zero out-of-scope disclosures.

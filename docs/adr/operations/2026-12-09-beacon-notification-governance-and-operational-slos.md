# ADR-OPERATIONS-20261209-beacon-notification-governance-and-operational-slos: Beacon Notification Consent, Dispatch-Time Eligibility, and Operational SLO Profiles

- **ID:** ADR-OPERATIONS-20261209-beacon-notification-governance-and-operational-slos
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** operations
- **Scope:** Beacon, Core
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-116, ADR-2217, ADR-2334, ADR-2453, ADR-2456, ADR-2512, ADR-2814
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2334` and `ADR-2814` establish the multi-channel notification retry dispatcher and MassTransit EF Core transactional outbox, while `ADR-2456` governs study-site effectivity. Three Beacon operational and communications ambiguities remain open:

- **`BEAC-AMB-710`:** Release activation and enrollment deadlines, production timeout budgets, retry limits, and workload profiles remain unsettled.
- **`BEAC-AMB-712`:** Divergence between server notification authority and local device reminders, plus channel consent, privacy-safe payloads, provider outcome vocabulary, retry budget, expiry, opt-out, and cancellation acknowledgement.
- **`BEAC-AMB-717`:** Ownership split between shared notification infrastructure (routing, privacy, delivery attempt identity, outcome) and Beacon (study trigger, scope, and eligibility at dispatch).

## 2. Decision Drivers & Constraints

- **Zero PHI in External Channels:** SMS, email, and mobile push notifications traverse untrusted third-party networks and must never carry PHI, clinical question text, or unblinded arm details.
- **Dispatch-Time Eligibility (`ADR-2453`, `ADR-2217`):** A participant who withdraws, loses membership, or opts out of a channel after a reminder was scheduled must never receive the dispatch.
- **Bounded Operational Resilience (`ADR-2334`, `ADR-2814`):** Timeouts, retries, and invitation/task expirations must be explicitly bounded and idempotent under provider failures.

## 3. Options Considered

### Option 1: Device-Authoritative Reminders and Unchecked Fire-and-Forget Provider Sends

- **Overview:** Let mobile clients schedule autonomous reminders and send queued server emails/SMS without re-checking participant consent or enrollment status.
- **Pros:**
  - ✅ Works without server dispatch checks.
- **Cons:**
  - ❌ Contacts withdrawn or opted-out participants, duplicates sends on provider timeout, and leaves indeterminate delivery states untracked.

### Option 2: Server-Authoritative Dispatch-Time Eligibility, Privacy-Safe Payloads, and Bounded SLO Contracts (Selected)

- **Overview:** Make server state authoritative over advisory local reminders; separate shared notification transport/outcomes from Beacon's dispatch-time eligibility and channel-consent checks; enforce zero-PHI payloads, normalized provider outcome states, and explicit timeout/retry/expiry budgets.
- **Pros:**
  - ✅ Suppresses ineligible/withdrawn deliveries cleanly and guarantees at most one logical eligible send per scheduled attempt.
  - ✅ Establishes deterministic operational timeout, retry, and expiry contracts for release activation and enrollment.
- **Cons:**
  - ❌ Requires explicit provider outcome normalization and reconciliation for `Indeterminate` delivery receipts.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Shared Platform vs. Beacon Notification Governance (`BEAC-AMB-712`, `BEAC-AMB-717`):**
  - **Shared Notifications Platform (`ADR-2334`, `ADR-2814`):** Owns channel adapters (email, SMS, push, in-app), stable `deliveryAttemptId` / idempotency keys, bounded exponential retry, expiry TTLs, cancellation acknowledgement, and normalized outcome vocabulary (`Queued`, `Sent`, `Delivered`, `Indeterminate`, `FailedPermanent`, `SuppressedIneligible`, `Cancelled`).
  - **Beacon Ownership:** Owns study trigger schedules, explicit per-channel participant communication consent and opt-out flags, and **dispatch-time eligibility verification**—immediately prior to provider handoff, Beacon re-checks active `Enrollment` (`ADR-2453`), active consent (`ADR-2217`), non-withdrawn status, and channel opt-in, suppressing ineligible deliveries (`SuppressedIneligible`) and deduplicating replays to one eligible attempt.
  - **Payloads & Local Reminders:** External channel payloads contain **zero PHI** and **zero clinical content**—only generic study-neutral prompts and opaque links to `Cadence.Beacon.Portal`. Local device reminders are strictly advisory and automatically cleared/suppressed when the server reports task completion, expiry, or withdrawal.
- **Release Activation & Operational SLO Profiles (`BEAC-AMB-710`):**
  - Study release activation (`ADR-2456`) and participant enrollment commands enforce explicit UTC activation/expiry deadlines (`ADR-2512`), bounded synchronous request timeouts, idempotent outbox retries (`ADR-116`, `ADR-2814`), and fail-closed rejection of expired invitations.
  - Production latency, concurrency, and workload envelopes are declared per deployment profile and verified via dependency-fault injection before pilot go-live.

## 5. Consequences & Trade-offs

- **Positive Impact:** Protects participant privacy across external channels, prevents post-withdrawal harassment, and makes notification delivery and release activation auditable and resilient.
- **Negative Impact / Technical Debt:** Providers returning ambiguous timeouts (`Indeterminate`) require reconciliation before retry to avoid duplicate SMS/email sends.
- **Mitigation Strategy:** Pass provider-supported idempotency keys on every send and treat `Indeterminate` as non-auto-retriable until reconciled or explicitly expired.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/beacon/`, `platform/core/`.
- **Verification Plan:** Exercise expired invitations, revoked membership between scheduling and dispatch, channel opt-out, provider loss/timeout (`Indeterminate`), duplicate dispatch replays (confirming one eligible attempt and zero ineligible sends), and interrupted release-activation dependencies.

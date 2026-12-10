# ADR-COMPLIANCE-20261209-beacon-participant-withdrawal-and-post-withdrawal-disposition: Beacon Participant Withdrawal, Pre-Effective Offline Queue, and Retained Consent Disposition

- **ID:** ADR-COMPLIANCE-20261209-beacon-participant-withdrawal-and-post-withdrawal-disposition
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** compliance
- **Scope:** Beacon, Core
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-116, ADR-2217, ADR-2258, ADR-2453, ADR-2454, ADR-2512
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2217`, `ADR-2453`, and `ADR-116` establish dynamic re-consent gating, bitemporal enrollment history, and durable offline ePRO reconciliation. However, `BEAC-AMB-704` leaves participant withdrawal policy unsettled across direct self-withdrawal versus staff referral, effective timestamps, immediate hold versus pre-effective offline queue processing, cancellation latency, re-entry, retained consent artifacts, and post-withdrawal portal access.

## 2. Decision Drivers & Constraints

- **ICH E6(R3) Participant Autonomy:** A participant's right to withdraw consent must take immediate operational effect on new study tasks and reminders (`< 1s` propagation) regardless of whether the study uses direct withdrawal or staff-assisted confirmation.
- **21 CFR Part 11 & Data Integrity (`ADR-2258`, `ADR-2454`):** Prior signed consent records and clinical observations collected before withdrawal must remain immutably retained for regulatory auditability—never hard-deleted.
- **Offline eCOA Edge Safety (`ADR-116`):** Reconnected devices syncing stale offline queues after withdrawal must neither silently admit post-withdrawal data nor silently discard legally collected pre-withdrawal evidence without adjudication.

## 3. Options Considered

### Option 1: Delay Hold Until Staff Sign-Off and Drop All Pending Offline Submissions

- **Overview:** Keep issuing eCOA tasks and reminders until a site coordinator processes a withdrawal ticket, then hard-reject every queued offline response.
- **Pros:**
  - ✅ Simple server state transition.
- **Cons:**
  - ❌ Continues contacting withdrawn participants and risks silently losing valid pre-withdrawal clinical observations.

### Option 2: Study-Configured Pathway with Immediate Hold, Pre-Effective Quarantine, and Immutable Evidence Retention (Selected)

- **Overview:** Support study-configured direct withdrawal or staff-referred withdrawal, trigger an immediate task/reminder hold on withdrawal intent (`< 1s`), route pre-effective offline submissions to staff-reviewed quarantine while rejecting post-withdrawal submissions, retain historical evidence immutably, and require explicit staff-authorized re-enrollment for re-entry.
- **Pros:**
  - ✅ Respects participant withdrawal immediately while preserving regulatory provenance and pre-withdrawal clinical integrity.
- **Cons:**
  - ❌ Requires a site-staff quarantine reconciliation queue for late-arriving pre-effective offline submissions.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Withdrawal Pathway & Effective Time (`BEAC-AMB-704`):**
  - Each study configures `WithdrawalMode` (`DirectParticipantWithdrawal` or `StaffAssistedReferral`).
  - Recording withdrawal intent immediately transitions the participant's enrollment (`ADR-2453`) into an active hold (`WithdrawalPending` or `Withdrawn`) with an authoritative UTC effective timestamp from `IClock` (`ADR-2512`), suppressing new eCOA task opens and cancelling pending reminders within `< 1s`.
- **Offline Queue Reconciliation:**
  - Reconnected offline submissions (`ADR-116`) with a cryptographically signed device capture timestamp **strictly prior** to the withdrawal effective timestamp enter a `PreWithdrawalQuarantine` queue for explicit site/sponsor disposition; submissions captured **at or after** the effective timestamp fail closed (`403`, `ParticipantWithdrawn`) with zero clinical mutation.
- **Retained Evidence, Portal Access & Re-Entry:**
  - Historical signed consents, withdrawal receipts, and pre-withdrawal eCOA responses remain immutably retained (`ADR-2454`, `ADR-2258`).
  - Post-withdrawal participant portal sessions are downgraded to read-only access to the participant's own signed consent and withdrawal receipts only (`0` active clinical tasks).
  - Study re-entry is never an in-place status flip; it requires an explicit staff-authorized new enrollment and fresh informed consent cycle (`ADR-2453`, `ADR-2217`).

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates post-withdrawal task/notification leakage while preventing silent loss of valid pre-withdrawal eCOA data.
- **Negative Impact / Technical Debt:** Site coordinators must disposition any late-arriving pre-withdrawal quarantined submissions.
- **Mitigation Strategy:** Surface quarantined pre-withdrawal items in the Atlas/Beacon site operations queue with clear capture vs. withdrawal timestamps.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/beacon/`, `platform/host/Cadence.Beacon.Portal/`, `packages/kernel/`.
- **Verification Plan:** Interrupt withdrawal propagation, replay stale offline submissions captured before and after withdrawal effective time, verify immediate reminder suppression, read-only receipt access, immutable retention, and blocked direct re-entry.

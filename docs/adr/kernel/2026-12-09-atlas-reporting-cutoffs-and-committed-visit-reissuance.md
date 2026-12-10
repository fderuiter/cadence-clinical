# ADR-KERNEL-20261209-atlas-reporting-cutoffs-and-committed-visit-reissuance: Atlas Bi-Temporal Reporting Cutoffs and Committed Visit Reissuance

- **ID:** ADR-KERNEL-20261209-atlas-reporting-cutoffs-and-committed-visit-reissuance
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Atlas, Core
- **GxP-Impact:** ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2246, ADR-2450, ADR-2453, ADR-2487, ADR-2507, ADR-2512
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2246` and `ADR-2453` establish bi-temporal PostgreSQL intervals and enrollment lifecycle history, while `ADR-2487` and `ADR-2507` define `ExpectedSchedule` as a pure function of `(ProtocolVersion, anchorEvents, asOf)`. Two open Atlas operational ambiguities (and master decision `ATLA-ADR-702`) remain:

- **`ATLA-AMB-702`:** Recruitment/enrollment reports must define whether counts reflect distinct current-status participants or qualifying milestone series, how corrections replay across cutoffs, and how report pickup enforces revoked access.
- **`ATLA-AMB-704` (`ATLA-ADR-702`):** Visit scheduling anchor precedence, collision warning vs. blocking, concurrent save handling, DST evaluation, and whether committed/distributed appointments are silently recalculated or explicitly reissued after an anchor shift remain undecided.

## 2. Decision Drivers & Constraints

- **Reproducible Historical Cutoffs (`ADR-2246`, `ADR-2453`):** Evaluating a historical cutoff after a later enrollment correction must reproduce the exact as-known counts at that cutoff.
- **No Silent Mutation of Distributed Commitments:** Once a visit appointment has been committed and communicated to a participant or site, silently rewriting its timestamp destroys operational reconciliation history.
- **Deterministic Clinical Time (`ADR-2512`):** All timestamps come from `IClock` in UTC with explicit site IANA timezone conversion across DST boundaries.

## 3. Options Considered

### Option 1: Mutable Current-State Counts and Silent In-Place Visit Recalculation

- **Overview:** Compute reports from mutable current participant rows and overwrite committed appointments in place whenever an anchor event changes.
- **Pros:**
  - ✅ Simpler reporting queries and scheduling tables.
- **Cons:**
  - ❌ Breaks historical cutoff reproducibility and silently invalidates distributed participant/site appointments.

### Option 2: Explicit Bi-Temporal Cutoff Modes and Committed Visit Reissuance (Selected)

- **Overview:** Support explicit bi-temporal cutoff queries distinguishing distinct participant status vs. milestone series; preserve committed appointments immutably and explicitly reissue linked successor appointments when anchors change.
- **Pros:**
  - ✅ Guarantees deterministic historical cutoff reproduction and full appointment reconciliation lineage.
  - ✅ Preserves `ExpectedSchedule` as a pure function (`ADR-2487`, `ADR-2507`).
- **Cons:**
  - ❌ Adds explicit `Superseded` / `Reissued` appointment states and reconciliation alerts for site coordinators.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Bi-Temporal Reporting & Pickup Scope (`ATLA-AMB-702`):**
  - Atlas recruitment/enrollment reports require an explicit bi-temporal cutoff `(asOfValidTime, asOfRecordedTime)` (`ADR-2246`, `ADR-2453`) and an explicit counting mode: `DistinctCurrentStatus` (one count per participant's effective status at cutoff) or `QualifyingMilestoneSeries` (immutable transition event series up to cutoff).
  - Corrections append new bi-temporal rows so replaying an earlier cutoff yields identical historical totals; report generation runs inside a snapshot transaction, and report download/pickup re-verifies caller scope at retrieval time (`403` on revoked access).
- **Anchor Precedence, Collisions, DST & Reissuance (`ATLA-AMB-704`, `ATLA-ADR-702`):**
  - Anchor precedence is deterministic: `RecordedClinicalAnchor > RandomizationDate > EnrollmentDate > PlannedBaseline`.
  - Overlapping site/room/staff slot collisions emit structured warnings by default and block only when a hard protocol exclusion or resource-exclusivity constraint is violated; concurrent appointment saves fail closed (`409`) via optimistic concurrency (`ADR-2450`).
  - All schedule windows and appointments store UTC instants from `IClock` (`ADR-2512`) and project wall-clock times in the site's pinned IANA timezone, handling spring-forward/fall-back DST transitions explicitly without shifting calendar day offsets.
  - When an anchor event changes after an appointment has already been committed/distributed, Atlas **never mutates the committed appointment in place**; it marks the prior commitment `SupersededByAnchorShift`, creates an explicitly linked reissued successor appointment, and emits a scoped reconciliation notice.

## 5. Consequences & Trade-offs

- **Positive Impact:** Settles `ATLA-ADR-702` with audit-grade appointment history and reproducible bi-temporal enrollment reporting.
- **Negative Impact / Technical Debt:** Site calendars must surface superseded-vs-reissued reconciliation tasks cleanly.
- **Mitigation Strategy:** Index appointment `supersedesAppointmentId` links and surface pending reconciliations in the Atlas site worklist.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/`, `packages/kernel/`.
- **Verification Plan:** Exercise enrollment and correction across two cutoffs, revoke report pickup access mid-flow, race competing appointment saves, test DST boundary transitions, and verify linked reissuance after an anchor shift.

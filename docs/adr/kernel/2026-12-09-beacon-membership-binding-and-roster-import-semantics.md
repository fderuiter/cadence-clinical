# ADR-KERNEL-20261209-beacon-membership-binding-and-roster-import-semantics: Beacon Identity-to-Membership Binding and Idempotent Roster Import Semantics

- **ID:** ADR-KERNEL-20261209-beacon-membership-binding-and-roster-import-semantics
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Beacon, Core
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2253, ADR-2256, ADR-2453, ADR-2458, ADR-2493, ADR-2667
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2253`, `ADR-2458`, and `ADR-2493` establish Keycloak authentication and the Core `IdentityVault`, while `ADR-2453` and `ADR-2667` establish bitemporal `Enrollment` records and fail-closed subject site scoping. Three Beacon enrollment and identity-binding ambiguities remain open:

- **`BEAC-AMB-707`:** Account verification, confirmed study membership, and enrollment references may be owned by different authorities; late enrollment or partial writes can corrupt attribution.
- **`BEAC-AMB-709`:** Bulk roster import must decide between independent per-row acceptance and atomic batch rejection, including safe idempotent replay.
- **`BEAC-AMB-713`:** Shared identity handles account verification, recovery, and session revocation, whereas Beacon must bind authenticated principals to authoritative study membership so recovered accounts with revoked membership never see protected tasks.

## 2. Decision Drivers & Constraints

- **Separate Authentication from Clinical Membership (`ADR-2453`, `ADR-2253`):** Holding a verified portal account must never imply active study enrollment or grant access to clinical tasks.
- **Gap-Free Enrollment Integrity (`ADR-2453`):** Enrollment numbers and study-site memberships must remain atomic, unique per tenant/study, and safe under retry/replay.
- **Fail-Closed Participant Perimeter (`ADR-2667`):** Account recovery or stale sessions for revoked memberships must expose zero protected study tasks or clinical attributes.

## 3. Options Considered

### Option 1: Auto-Provision Study Membership on Portal Sign-Up and Best-Effort Roster Imports

- **Overview:** Treat verified portal accounts as active study participants immediately and silently skip malformed rows during roster imports.
- **Pros:**
  - ✅ Faster self-registration flow.
- **Cons:**
  - ❌ Grants unauthorized access to unverified/revoked accounts and produces ambiguous partial roster states on replay.

### Option 2: Two-Stage Identity-to-Enrollment Binding and Deterministic Idempotent Roster Import (Selected)

- **Overview:** Keep account verification/recovery in shared identity (`Keycloak` + `IdentityVault`), treat Core `Enrollment` (`ADR-2453`) as the sole authority for study membership with an explicit `PendingMembership` state, and default roster import to pre-validated atomic batch commits (with explicit opt-in per-row manifest mode) keyed for safe replay.
- **Pros:**
  - ✅ Guarantees recovered accounts with revoked membership see zero protected tasks.
  - ✅ Eliminates duplicate enrollments and ambiguous partial roster writes on replay.
- **Cons:**
  - ❌ Portal clients must handle the distinct `PendingMembership` / `NoActiveEnrollment` state cleanly.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Authoritative Two-Stage Membership Binding (`BEAC-AMB-707`, `BEAC-AMB-713`):**
  - **Shared Identity:** Keycloak (`ADR-2493`) + `IdentityVault` (`ADR-2253`, `ADR-2458`) own account verification, credential recovery, and session revocation.
  - **Authoritative Membership:** Core's bitemporal `Enrollment` (`ADR-2453`) is the sole authority for active `(tenantId, studyId, siteId, participantId, enrollmentNumber)` membership.
  - **Pending & Revoked States:** A verified or recovered portal account without an active `Enrollment` (including after membership revocation) receives an explicit `PendingMembership` / `NoActiveEnrollment` response and **zero** protected study tasks, schedules, or clinical metadata (`ADR-2667`). Late enrollment confirmation binds atomically to the verified `ParticipantId` without overwriting prior attribution.
- **Roster Import Granularity & Safe Replay (`BEAC-AMB-709`):**
  - Roster imports execute a mandatory upfront validation pass and default to **atomic batch commit** (all-or-nothing, returning per-row validation errors on failure with zero partial enrollments).
  - An explicit `Mode=RowIndependent` opt-in may be authorized for large site onboarding batches, returning a deterministic per-row outcome manifest (`Created`, `AlreadyEnrolledIdempotent`, `RejectedValidation`).
  - Both modes require a batch `Idempotency-Key` and natural key `(studyId, siteId, externalParticipantRef)` so replaying an interrupted import never creates duplicate enrollments or gaps in enrollment numbering (`ADR-2453`).

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes identity-vs-enrollment privilege escalation gaps and makes site roster onboarding deterministic and replay-safe.
- **Negative Impact / Technical Debt:** Portal UI and downstream consumers must render explicit pending-membership states when enrollment is awaiting site confirmation.
- **Mitigation Strategy:** Include `membershipStatus` in the signed participant session capability manifest.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/beacon/`, `platform/host/Cadence.Beacon.Portal/`, `packages/kernel/`.
- **Verification Plan:** Exercise account recovery for a participant with revoked membership (verifying zero protected tasks), test delayed/repeated membership confirmation, and verify both atomic and idempotent-replay roster imports with valid and invalid rows.

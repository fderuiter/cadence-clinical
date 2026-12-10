# ADR-SECURITY-20261209-atlas-blinding-hygiene-and-emergency-disclosure-boundary: Atlas Blinding Hygiene and Emergency Disclosure Boundary

- **ID:** ADR-SECURITY-20261209-atlas-blinding-hygiene-and-emergency-disclosure-boundary
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** security
- **Scope:** Atlas, Core
- **GxP-Impact:** Blinding/RLS, 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2259, ADR-2455, ADR-2471, ADR-2515, ADR-2548, ADR-2590, ADR-2644
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2548` and `ADR-2644` enforce PostgreSQL forced RLS and study/site isolation across Atlas, while `ADR-2471` and `ADR-2590` govern masked lineage reads and visible-only counts. However, `ATLA-AMB-703` leaves Atlas-specific emergency disclosure authority, controlled reason vocabulary, revocation behavior, oversight visibility, and protection against accidental blinding leakage in monitoring journals and routine projections unresolved.

## 2. Decision Drivers & Constraints

- **Strict Schema-Per-Product Blinding (`K-XS-2`, `ADR-2548`):** Treatment arm tables live exclusively in the `allocate` schema under a dedicated role; Atlas runtime roles must never read `allocate` treatment assignments.
- **Controlled Emergency Break-Glass (`21 CFR Part 11`, `ICH E6(R3)`):** Emergency unblinding must require explicit dedicated authority, a controlled reason code, single-use step-up attestation (`ADR-2259`, `ADR-2515`), and immediate revocation enforcement.
- **Zero Side-Channel Leakage (`ADR-2590`):** Monitoring journals, visit letters, routine reports, error messages, counts, and notifications must never disclose unblinded treatment arm details to blinded staff.

## 3. Options Considered

### Option 1: Store Emergency Unblinding Notes Inside Routine Atlas Monitoring Journals

- **Overview:** Allow authorized clinicians to record emergency unblinding details in general Atlas operational journals with UI-level hiding.
- **Pros:**
  - ✅ Reuses existing journal views.
- **Cons:**
  - ❌ Creates severe blinding-leakage risk across exports, search, counts, and routine CRA/sponsor views.

### Option 2: Dedicated Attested Emergency Disclosure Boundary Isolated from Routine Atlas Surfaces (Selected)

- **Overview:** Prohibit treatment-arm reads/storage in routine Atlas tables and journals; isolate emergency disclosure behind a dedicated, time-bounded, single-use attested capability with controlled reason codes, immediate revocation, and unblinded-only oversight visibility.
- **Pros:**
  - ✅ Preserves defense-in-depth blinding isolation across all routine Atlas outputs, counts, and notices.
  - ✅ Provides complete, tamper-evident auditability for emergency disclosures.
- **Cons:**
  - ❌ Requires separate unblinded oversight views and explicit operational SOPs for emergency disclosure review.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Dedicated Emergency Authority & Reason Vocabulary (`ATLA-AMB-703`):**
  - Emergency unblinding disclosure is authorized only via a dedicated, non-inheritable kernel capability (`ADR-2455`) paired with a single-use Part 11 step-up signature token (`ADR-2259`, `ADR-2515`) and a mandatory controlled reason code (`MEDICAL_EMERGENCY`, `REGULATORY_SAFETY_REPORTING`, `DSM_BOARD_REVIEW`, `PHARMACY_DISPENSING_VERIFICATION`).
  - Routine Atlas roles (CRA, study manager, blinded monitor, site coordinator) hold zero access to treatment assignments or disclosure payloads.
- **Isolation & Revocation:**
  - Monitoring journals, routine operational projections, error responses, counts (`ADR-2590`), and standard notifications exclude treatment-arm attributes and disclosure flags.
  - Revoking emergency disclosure authority takes effect immediately (`< 1s`, `ADR-2455`), terminating further disclosure reads while retaining immutable audit evidence visible solely to authorized unblinded oversight/safety roles (`ADR-2471`).

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates accidental unblinding through Atlas operational journals, counts, and notices while supporting compliant break-glass workflows.
- **Negative Impact / Technical Debt:** Unblinded oversight requires a dedicated role-gated audit view rather than piggybacking on routine CRA dashboards.
- **Mitigation Strategy:** Enforce role-based blinding assertions in integration tests covering Atlas journals, exports, counts, and notifications before and after revocation.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/`, `packages/kernel/`, `platform/core/`.
- **Verification Plan:** Compare dedicated authorized emergency disclosure outputs against routine Atlas journals, projections, counts, errors, and notices before and after capability revocation under real PostgreSQL RLS roles.

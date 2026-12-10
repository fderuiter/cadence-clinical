# ADR-COMPLIANCE-20261209-blueprint-review-independence-and-diff-governance: Blueprint Independent Review, Amendment Rationale, and Dual-Scope Diff Governance

- **ID:** ADR-COMPLIANCE-20261209-blueprint-review-independence-and-diff-governance
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** compliance
- **Scope:** Blueprint, Core
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-042, ADR-2259, ADR-2452, ADR-2455, ADR-2475, ADR-2486, ADR-2515
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2452` governs protocol version lifecycle transitions (`Draft → InReview → Approved`) and `ADR-2455` governs bitemporal kernel authority grants. Two Blueprint governance ambiguities remain open:

- **`BLUE-AMB-703`:** Independent review enforcement, self-approval prohibition, delegated approval grants, and mandatory version-specific amendment rationale linkage are not explicitly decided.
- **`BLUE-AMB-716`:** Whether Blueprint exposes a formal review queue and dedicated version difference view—and how authorization applies across both inputs of a diff—remains undecided.

## 2. Decision Drivers & Constraints

- **ICH E6(R3) & 21 CFR Part 11 Separation of Duties:** Regulated major protocol releases must not be self-approved by their substantive author and must carry attributable step-up e-signatures (`ADR-2259`, `ADR-2515`).
- **Fail-Closed Dual-Input Authorization (`K-AUTH-4`):** Version comparison must never leak protected or out-of-scope protocol attributes when the caller lacks read authority on either version.
- **Traceable Amendment Lineage (`ADR-2475`):** Every post-initial major release must link explicitly to its predecessor `ProtocolVersion` and structured amendment rationale.

## 3. Options Considered

### Option 1: Rely on Ad-Hoc Manual Version Reads Without Separation of Duties

- **Overview:** Allow any user with publisher permissions to approve their own drafts and leave version comparison to client-side manual inspection.
- **Pros:**
  - ✅ Simpler backend workflow surface.
- **Cons:**
  - ❌ Fails ICH E6(R3) independent review expectations and risks inconsistent client-side diffing or partial-scope leakage.

### Option 2: Enforced Independent Review Queue and Dual-Authorized Server Diff (Selected)

- **Overview:** Enforce server-side separation of duties, active grant verification, and mandatory amendment rationale on `InReview → Approved`; route reviews via capability-keyed queues (`ADR-2486`) and serve version diffs only when both compared versions are authorized.
- **Pros:**
  - ✅ Enforces Part 11 / ICH E6(R3) review independence deterministically on the server.
  - ✅ Prevents existence or attribute leakage in version comparisons.
- **Cons:**
  - ❌ Requires at least two distinct authorized principals (author and reviewer/approver) for regulated major protocol approvals.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Independent Review & Amendment Rationale (`BLUE-AMB-703`):**
  - Transitioning a `ProtocolVersion` from `InReview` to `Approved` fails closed (`403`) if the approving principal is the last substantive draft author (self-approval is prohibited for regulated major releases).
  - Approval re-verifies an active, non-revoked kernel capability grant (`ADR-2455`) at commit time and requires a single-use Part 11 step-up signature token (`ADR-2259`, `ADR-2515`) bound to the canonical content hash (`ADR-2452`).
  - Any successor major `ProtocolVersion` requires a non-empty structured amendment rationale (`reasonCode`, `summary`, `predecessorVersionId`) persisted atomically with the approval command (`ADR-2475`).
- **Review Queue & Difference View (`BLUE-AMB-716`):**
  - Formal protocol review assignments use Core's capability-keyed work queue (`ADR-2486`) with explicit reviewer independence checks.
  - Blueprint provides a dedicated server-computed version difference endpoint (`ADR-042`, `ADR-2475`) that evaluates the requester's read scope independently on **both** `leftVersionId` and `rightVersionId`; denial on either side fails closed (`403`) with zero protected values returned.

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes regulatory review-independence gaps and guarantees authorization parity across version comparisons.
- **Negative Impact / Technical Debt:** Sandbox/demo setups require distinct seeded designer and approver personas to exercise full release workflows.
- **Mitigation Strategy:** Seed distinct designer and approver accounts in local development bootstrap (`ADR-2543`).

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/blueprint/`, `packages/kernel/`.
- **Verification Plan:** Add integration tests verifying self-approval denial, revoked-delegate denial between review and lock, mandatory amendment rationale persistence, and dual-input diff denial when one version is outside caller scope.

# ADR-KERNEL-20261209-atlas-document-version-custody-placement-and-review-races: Atlas Document Version Custody, Placement Grant Parity, and Review Race Resolution

- **ID:** ADR-KERNEL-20261209-atlas-document-version-custody-placement-and-review-races
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Atlas, Core
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2259, ADR-2289, ADR-2411, ADR-2450, ADR-2454, ADR-2455, ADR-2515, ADR-2548, ADR-2590, ADR-2644
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2454` establishes immutable, SHA-256 hash-addressed evidence artifacts and `ADR-2289` defines the eTMF QC review state machine. Three closely coupled document custody and review ambiguities remain open in Atlas:

- **`ATLA-AMB-709`:** Mutable draft saves versus immutable retained byte versions, empty-current placeholder retrieval, metadata continuity, and concurrent check-in handling.
- **`ATLA-AMB-710`:** Destination grant inheritance for copies, and authorization parity across direct reads, search, counts, and derivative artifacts immediately after move, copy, or restore.
- **`ATLA-AMB-711`:** Review task assignment, triggers, escalation, version replacement during pending review, resubmission, signature binding, and races between human decisions and timed escalations.

## 2. Decision Drivers & Constraints

- **Immutable Retained Evidence (`21 CFR Part 11`, `ADR-2454`):** Once a document version is checked in or retained, its bytes and SHA-256 digest must never be overwritten.
- **Zero Authorization Convergence Windows (`ADR-2548`, `ADR-2590`):** Moving or copying a document across sites or binders must never expose destination-restricted or moved-out content to origin-only readers while search indexes catch up.
- **Exact-Version Review & Signing (`ADR-2259`, `ADR-2515`):** A QC approval or e-signature must bind strictly to one `(artifactId, versionHash)` and never silently carry over to a replaced version.

## 3. Options Considered

### Option 1: Mutable In-Place Content Updates with Eventually Consistent Placement ACLs

- **Overview:** Overwrite artifact bytes on draft edits, infer copy grants from origin ACLs, and rely on background search re-indexing for move visibility.
- **Pros:**
  - ✅ Lower storage churn for rapidly edited drafts.
- **Cons:**
  - ❌ Risks losing historical bytes, leaks moved documents to origin-only readers, and allows approvals to bind to replaced content.

### Option 2: Immutable Checked-In Versions, Atomic Destination-Scoped Placement, and Version-Locked Review Races (Selected)

- **Overview:** Allow mutable metadata only on uncommitted drafts while making every checked-in version immutable; bind copy/move/restore grants atomically to destination scope with live-scope filtering; lock review tasks and signatures to exact `(artifactId, versionHash)` with optimistic concurrency on human-vs-timer races.
- **Pros:**
  - ✅ Guarantees zero lost bytes, immediate authorization parity, and unambiguous review/signature lineage.
- **Cons:**
  - ❌ Replacing a pending version cancels in-flight review tasks and requires fresh reviewer sign-off.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Version Custody & Concurrent Check-In (`ATLA-AMB-709`):**
  - Uncommitted placeholder slots with no uploaded bytes return an explicit `Placeholder` status (never a broken-byte error).
  - Every checked-in or retained document version is stored as immutable, SHA-256 hash-addressed bytes (`ADR-2454`, `ADR-2411`) with monotonic version numbering and preserved metadata lineage. Concurrent check-ins against the same base version fail closed (`409`) via optimistic concurrency (`ADR-2450`).
- **Move, Copy & Restore Grant Parity (`ATLA-AMB-710`):**
  - **Copy:** Copies inherit the **destination** binder/site scope grants (never retaining origin-only explicit grants).
  - **Move & Restore:** Moves and restores update scope atomically inside the write transaction under `ClinicalScopeGuard` (`ADR-2548`, `ADR-2644`). All direct reads, search queries, counts (`ADR-2590`), and derivative previews evaluate live destination scope at read time so origin-only readers lose access immediately with zero convergence window.
- **Review Workflow, Version Replacement & Race Resolution (`ATLA-AMB-711`):**
  - Review tasks (`ADR-2289`) bind to exact `(artifactId, versionNumber, contentHash)` and verify reviewer capability grants at decision time (`ADR-2455`).
  - Uploading a replacement version while review is pending immediately transitions the prior pending task to `SupersededByNewVersion` and opens a fresh review task on the new version; resubmission requires a fresh step-up Part 11 e-signature (`ADR-2259`, `ADR-2515`).
  - Concurrent human review decisions and timed escalations serialize via optimistic concurrency (`ADR-2450`) so at most one terminal decision commits per version and duplicate/replayed actions are idempotent or rejected (`409`).

## 5. Consequences & Trade-offs

- **Positive Impact:** Closes high-severity GxP data-integrity, authorization-convergence, and review-race vulnerabilities in Atlas eTMF/eISF.
- **Negative Impact / Technical Debt:** Search queries must join or filter against live committed scope predicates rather than relying solely on denormalized index ACLs.
- **Mitigation Strategy:** Enforce live PostgreSQL RLS (`ADR-2548`) and scope-filtered search contributors (`ADR-2484`).

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/atlas/`, `packages/kernel/`.
- **Verification Plan:** Test empty placeholder retrieval, concurrent check-in `409` rejection, origin-only vs. destination-only readers immediately after move/copy/restore (including counts and derivatives), pending-version replacement invalidation, and human-vs-escalation concurrency races.

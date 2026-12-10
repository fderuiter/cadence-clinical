# ADR-STANDARDS-20261209-blueprint-terminology-and-library-release-gating: Blueprint Terminology, Library Pinning, and Collection Binding Release Gating

- **ID:** ADR-STANDARDS-20261209-blueprint-terminology-and-library-release-gating
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** standards
- **Scope:** Blueprint, Core
- **GxP-Impact:** USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2252, ADR-2452, ADR-2460, ADR-2470, ADR-2503
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2460` and `ADR-2470` establish tenant-scoped standards packages and pinned code-system versions, while `ADR-2252` and `ADR-2503` establish CDISC Biomedical Concepts (`ConceptRef`) and reusable `CollectionSpecification` library blocks. Two open Blueprint ambiguities remain:

- **`BLUE-AMB-702`:** Edit, validation, and lock boundaries lack explicit gating rules for absent terminology terms, retired library definitions, and unresolved study requests, as well as historical snapshot stability after later library updates.
- **`BLUE-AMB-719`:** Precedence between study-linked collection bindings and independently selected form inputs—and whether unmapped concepts block downstream handoff—remains undecided.

## 2. Decision Drivers & Constraints

- **Reproducible Historical Snapshots (`K-TRUTH-1`, `ADR-2452`):** Re-reading a released `ProtocolVersion` after terminology or library updates must return the exact pinned definitions effective at release time.
- **Authoring Ergonomics vs. Release Rigor:** Draft authoring must allow iterative work-in-progress without silently admitting unresolved or retired definitions into locked protocol releases.
- **Semantic Traceability (`ADR-2252`):** Study-level biomedical concept bindings must remain authoritative across Blueprint-to-Folio compilation.

## 3. Options Considered

### Option 1: Soft Warnings at All Lifecycle Boundaries

- **Overview:** Allow absent terms, retired library definitions, unresolved requests, and unmapped concepts to pass lock and compilation with advisory warnings only.
- **Pros:**
  - ✅ Minimal friction during early protocol drafting.
- **Cons:**
  - ❌ Permits broken terminology references and unmapped collection items into regulated production releases.

### Option 2: Progressive Boundary Gating with Study-Linked Precedence (Selected)

- **Overview:** Permit advisory warnings during `Draft` edits, enforce fail-closed validation and lock gates at `InReview`/`Approved`, freeze pinned references on snapshots, and give study-linked collection bindings strict precedence over ad-hoc form selections.
- **Pros:**
  - ✅ Preserves iterative authoring velocity while guaranteeing zero unresolved semantic references in approved releases.
  - ✅ Ensures deterministic historical reads regardless of subsequent library retirements.
- **Cons:**
  - ❌ Requires explicit steward resolution or documented non-standard attestation before protocol approval.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Lifecycle Boundary Gating (`BLUE-AMB-702`):**
  - **Draft Edit:** Absent terms, retired library items, and open library requests emit structured advisory diagnostics without blocking draft saves.
  - **Validation & Lock (`InReview → Approved`):** Fail closed (`422`) if any referenced term is absent from the study's pinned code-system release (`ADR-2470`), if a referenced library definition is retired without an explicit legacy pin, or if a blocking study library request remains unresolved.
  - **Snapshot Immutability:** Approved `ProtocolVersion` snapshots freeze immutable `(StandardsPackageVersion, CodeSystemVersion, ConceptRef)` pins (`ADR-2452`, `ADR-2460`); subsequent library retirements or updates never alter historical snapshot reads.
- **Collection Binding Precedence (`BLUE-AMB-719`):**
  - Study-linked collection bindings (`ProtocolDesign` → `CollectionSpecification` via `ConceptRef`, `ADR-2252`, `ADR-2503`) take precedence over independently selected form inputs for the same concept occurrence.
  - Unmapped concepts block release handoff to Folio/DDF compilation unless explicitly classified as study-specific non-standard items with documented steward attestation.

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates silent terminology drift, guarantees deterministic historical protocol reads, and aligns Blueprint-to-Folio handoff semantics.
- **Negative Impact / Technical Debt:** Study designers must clear pending library requests or attest non-standard concepts prior to lock.
- **Mitigation Strategy:** Surface real-time boundary readiness diagnostics in the Blueprint authoring workspace before submission for review.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/blueprint/`, `packages/kernel/`, `packages/ddf/`.
- **Verification Plan:** Add Blueprint lifecycle boundary tests comparing the same design across edit, validation, and lock with absent terms, retired definitions, pending requests, and mapped vs. unmapped concept occurrences, plus post-library-change historical snapshot readback assertions.

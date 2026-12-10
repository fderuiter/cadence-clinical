# ADR-KERNEL-20261209-blueprint-schedule-cardinality-and-batch-atomicity: Blueprint Schedule Cardinality, Acyclicity, and Atomic Batch Mutations

- **ID:** ADR-KERNEL-20261209-blueprint-schedule-cardinality-and-batch-atomicity
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Blueprint, Core
- **GxP-Impact:** USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-086, ADR-2449, ADR-2475, ADR-2487, ADR-2507
- **Enforced-By:** Scheduled: Phase 5
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2487` and `ADR-2507` define `ExpectedSchedule` as a pure function of `(ProtocolVersion, anchorEvents, asOf)` supporting anchored visits and cycles, while `ADR-2475` models the Schedule of Activities (SoA) as a rendering with typed amendment directives. However, `BLUE-AMB-705` highlights unresolved Blueprint schedule semantics:

- Transaction scope for mixed-validity batch add/remove SoA assignment operations.
- Expanded schedule cardinality for study groups, parts, and repeating visit cycles.
- Timing window bound ordering and rejection of cyclic visit anchor graphs.

## 2. Decision Drivers & Constraints

- **All-or-Nothing Audited Commits (`ADR-2449`):** Partial mutations in a single SoA batch command leave protocol schedules in inconsistent intermediate states and fragment audit lineage.
- **Deterministic Schedule Evaluation (`K-TIME-7`, `ADR-2487`):** Schedule expansion must terminate deterministically with finite, unambiguous visit occurrences.

## 3. Options Considered

### Option 1: Best-Effort Partial Batch Commits

- **Overview:** Apply valid add/remove items in a batch and return warnings for failed items.
- **Pros:**
  - ✅ Allows partial progress on malformed bulk payloads.
- **Cons:**
  - ❌ Breaks atomic SoA invariants, complicates undo/replay, and creates ambiguous audit states.

### Option 2: Atomic Kernel Batch Transactions and Strict Schedule Graph Invariants (Selected)

- **Overview:** Execute every SoA batch mutation as a single atomic kernel command with per-item RFC 7807 validation errors on rollback, and enforce finite repetition bounds, ordered timing windows, and DAG acyclicity on visit anchors.
- **Pros:**
  - ✅ Guarantees zero partial writes and deterministic schedule expansion.
  - ✅ Gives callers complete per-item error diagnostics to correct mixed batches cleanly.
- **Cons:**
  - ❌ Callers must fix all invalid items in a mixed batch before resubmitting.

## 4. Decision Outcome

- **Chosen Option:** Option 2.
- **Atomic Mixed-Batch Scope (`BLUE-AMB-705`):** Multi-item SoA add/remove operations execute inside one `IKernelCommandSender` transaction (`ADR-2449`). If any item fails validation or authorization, the entire batch rolls back with zero committed changes and returns `422` containing per-item RFC 7807 error pointers (`ADR-086`).
- **Expanded Cardinality & Cycle Rejection:**
  - Every repeating cycle or grouped part must declare explicit finite repetition bounds (`minCount >= 0`, `maxCount >= minCount`, bounded ceiling) so `ExpectedSchedule` expansion (`ADR-2487`, `ADR-2507`) is strictly finite and deterministic.
  - Visit timing windows must satisfy `windowLower <= targetOffset <= windowUpper` with explicit calendar/day units.
  - Anchor relationships between visits form a strict Directed Acyclic Graph (DAG); any mutation introducing a self-anchor or multi-hop anchor cycle is rejected fail-closed at save and validation boundaries.

## 5. Consequences & Trade-offs

- **Positive Impact:** Eliminates half-applied schedule edits and guarantees safe, terminating schedule projections for Folio and Atlas.
- **Negative Impact / Technical Debt:** Bulk UI edits must validate or display aggregated batch errors before commit.
- **Mitigation Strategy:** Provide stateless pre-commit validation previews in Blueprint before invoking the atomic batch command.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `products/blueprint/`, `packages/kernel/`.
- **Verification Plan:** Add unit and integration tests exercising mixed-validity batches (confirming zero persisted changes on rollback), expanded counts across groups/parts/repeats, invalid window bounds, and cyclic anchor graph rejection.

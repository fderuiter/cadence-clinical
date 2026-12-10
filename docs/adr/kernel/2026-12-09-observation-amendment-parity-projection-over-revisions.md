# ADR-KERNEL-20261209-observation-amendment-parity-projection-over-revisions: Observation Amendment Parity Projection Over ADR-2621 Revisions

- **ID:** ADR-KERNEL-20261209-observation-amendment-parity-projection-over-revisions
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core, Workspace
- **GxP-Impact:** Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2621
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/ObservationParityTests.cs

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `ADR-2621` established that clinical observation corrections append insert-only `ObservationRevision` rows under a stable `ObservationId` so eCRF queries, SDV assertions, coding, and lineage references never break across corrections. The `bc-09` benchmark specification (`WORK-FEAT-757`, `WORK-AMB-718`, `WORK-ADR-706`) expects Workspace and exchange consumers amending a final structured observation to observe:

1. An amended successor referencing its predecessor, with the predecessor marked voided carrying the correction reason when a valid value changes.
2. No newly voided predecessor when an observation is saved unchanged.
3. Denial with zero committed state changes when the caller lacks the required operation grant.

## 2. Decision Drivers & Constraints

- Preserve `ADR-2621` stable `ObservationId` and insert-only `ObservationRevision` persistence so eCRF queries, SDV assertions, coding, and lineage references never break.
- Fail closed before state mutation when callers lack the required operation grant.
- Retain all predecessor revisions immutably for historical reconstruction and auditability.

## 3. Options Considered

1. **Replace `ObservationId` on each amendment**: Breaks existing eCRF queries, SDV assertions, and `KernelObservationPostgresTests`.
2. **Non-destructive parity projection adapter over `ObservationRevision` (chosen)**: Preserves `ADR-2621` persistence while projecting successor/predecessor amendment semantics for Workspace and exchange consumers.

## 4. Decision Outcome

Ratify `WORK-ADR-706` and resolve `WORK-AMB-718` by keeping `ADR-2621`'s stable `ObservationId` and insert-only `ObservationRevision` persistence model intact, and exposing a non-destructive Workspace/exchange parity projection adapter (`ObservationParityService.AmendFinalObservationAsync`) over `Observation` revisions:

- **Unchanged save:** Compares the proposed `ObservationValue` against the current head revision; when identical, returns a no-op outcome (`Amended = false`, `PredecessorVoided = false`) without appending a revision or voiding any predecessor.
- **Changed save:** Appends immutable `ObservationRevision` `n + 1` under the stable `ObservationId` via `Observation.Correct(...)` (preserving `ADR-2621` and `KernelObservationPostgresTests`), and projects an `AmendedObservationProjection` pairing the new successor revision with the superseded predecessor revision marked `IsVoided = true` and carrying the correction reason.
- **Unauthorized caller:** Fails closed before mutating state, returning `403` (`K.Observation.Unauthorized`) with zero revisions appended.
- **External payload retention (`WORK-AMB-718`):** All structured predecessor revisions remain immutably retained in `Observation.Revisions` under the stable `ObservationId` for historical reconstruction and controlled retention disposition.

## 5. Consequences & Trade-offs

- Zero rework to Folio eCRF, SDV, query, or `KernelObservationPostgresTests`.
- `WORK-FEAT-757` achieves `3/3` parity assertions while preserving `K-FACT-1` and `ADR-2621`.

## 6. Implementation & Verification

- Verified by `tests/Cadence.UnitTests/Kernel/ObservationParityTests.cs` and `KernelObservationPostgresTests`.

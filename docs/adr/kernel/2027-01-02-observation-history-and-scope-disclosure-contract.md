# ADR-KERNEL-20270102-observation-history-and-scope-disclosure-contract: Observation Hierarchy, Encounter Linkage, Version-Anchored History, and Disclosure Semantics

- **ID:** ADR-KERNEL-20270102-observation-history-and-scope-disclosure-contract
- **Date:** 2027-01-02
- **Last-Revised:** 2027-01-02
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core, Workspace
- **GxP-Impact:** Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2455, ADR-2548, ADR-2620, ADR-2621, ADR-SECURITY-20261213-patient-identity-authorization-and-disclosure-contract
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/KernelObservationHierarchyHostPostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Closing `bc-09` (`WORK-FEAT-755`, `WORK-FEAT-756`, `WORK-FEAT-758`) under `WORK-AMB-716` requires an explicit, enforceable disclosure and integrity contract across four Kernel observation surfaces:

1. **Recursive Observation Groups (`WORK-FEAT-755`):** Multi-level clinical panels (e.g., vitals panel -> blood pressure sub-group -> systolic/diastolic members) require a valueless parent container (`is_group = true`, `MissingValue(NotApplicable)`) persisted atomically with valid typed child members and nested groups, while rejecting self-references, payload cycles, and persisted-ancestor cycles (`422 K.Observation.GroupCycleDetected`) without committing partial rows.
2. **Encounter-Linked Observations & Authoritative Patient Derivation (`WORK-FEAT-756`):** `ClinicalEncounter` and `ClinicalVisit` must be persisted in `KernelDbContext` under forced PostgreSQL Tenant RLS (`EnableTenantIsolation`). When an observation references an encounter, the encounter's `ParticipantId` is authoritative: any conflicting submitted `participant_ref` is overridden and reconciled on the immutable revision audit trail.
3. **Version-Anchored Predecessor-Only History (`WORK-FEAT-758`):** Callers referencing `observation:<uuid>@N` on `GET /api/v1/kernel/observations/{observationRef}` or `GET /api/v1/kernel/observations/{observationRef}/history` must receive only revisions `1..N` with predecessor linkage (`predecessor_revision_number`), excluding later revisions `> N`, while preserving `K-AUTH-4` blinding masks.
4. **Fail-Closed Scope Disclosure (`WORK-AMB-716`):** Direct reads, version-anchored history, group member traversal, and encounter-linked observation lists (`GET /api/v1/kernel/encounters/{encounterRef}/observations`) must never disclose existence or non-zero counts to unauthorized callers.

## 2. Decision Drivers & Constraints

- **GxP Data Integrity (`PRD-SYS-001`, `ADR-2620`, `ADR-2621`):** All mutations commit through `IKernelCommandSender` with mandatory change reasons, `IClock` timestamps, and full rollback on cycle or validation failure.
- **Authorization & Blinding (`ADR-2455`, `ADR-2548`, `K-AUTH-4`):** Write operations require `observation.record` at the target enrollment scope (`403 K.Authorization.Denied` when missing). Reads enforce `INodeVisibility` and blinding masks.
- **Zero Unauthorized Disclosure (`ADR-SECURITY-20261213-patient-identity-authorization-and-disclosure-contract`):** Missing target visibility returns `404 Not Found` with zero count or existence metadata.

## 3. Options Considered

### Option 1: Kernel-Native Hierarchy, Persisted Encounters, and Fail-Closed Disclosure Projections (Selected)

- **Pros:** Extends `kernel.observations` (`is_group`, `parent_group_id`, `encounter_id`) and persists `kernel.clinical_visits`, `kernel.clinical_encounters`, and `kernel.encounter_participations` under forced PostgreSQL RLS; enforces atomic multi-aggregate group writes via `ObservationGroupMultiAggregateRule`; enforces `INodeVisibility` and `K-AUTH-4` blinding uniformly across observation, member, history, and encounter-observation endpoints.
- **Cons:** Adds three kernel tables and recursive ancestor/descendant checks on group writes and reads.

### Option 2: Client-Side Filtering or Separate Projection Service

- **Pros:** Avoids schema changes on `kernel.observations`.
- **Cons:** Breaks single-transaction atomicity (`K-TX-2`), risks leaking unauthorized counts or later revisions across service boundaries, and violates the 2+8 architecture boundary.

## 4. Decision Outcome

1. **Recursive Observation Groups (`WORK-FEAT-755`):**
   - `POST /api/v1/kernel/observations/groups` dispatches `RecordObservationGroup` through `IKernelCommandSender` (authorized by `observation.record`).
   - Parent and nested group containers are persisted with `is_group = true` and valueless `MissingValue(NotApplicable)`; leaf members require valid typed values.
   - DFS cycle detection over the submitted tree plus persisted-ancestor walk rejects any cycle with `422 K.Observation.GroupCycleDetected` and commits zero rows.
   - `GET /api/v1/kernel/observations/{observationRef}/members` returns visible descendants with `depth` and `parent_group_ref`, returning `404` when the root group is not visible to the caller.
2. **Persisted Encounters & Subject Reconciliation (`WORK-FEAT-756`):**
   - `kernel.clinical_visits`, `kernel.clinical_encounters`, and `kernel.encounter_participations` are mapped in `KernelDbContext` with forced PostgreSQL Tenant RLS (`EnableTenantIsolation`).
   - Recording an observation with `encounter_ref` verifies the non-voided `ClinicalEncounter`, derives `ParticipantId = encounter.ParticipantId`, and appends `[Encounter subject reconciled to authoritative encounter patient]` to the immutable revision reason whenever a conflicting `participant_ref` or enrollment participant was submitted.
   - `GET /api/v1/kernel/encounters/{encounterRef}/observations` returns linked observations visible to the caller (applying `K-AUTH-4` blinding masks); if the encounter does not exist or the caller has no authorized access to any linked scope, it fails closed with `404 Not Found` and zero count disclosure.
3. **Version-Anchored Predecessor-Only History (`WORK-FEAT-758`):**
   - `GET /api/v1/kernel/observations/{observationRef}` and `GET /api/v1/kernel/observations/{observationRef}/history` accept optional `@N` revision anchors.
   - When anchored at `@N`, responses project strictly revisions `1..N` (setting `as_of_revision = N`, `predecessor_revision_number`, and `value` as of revision `N`), never exposing revisions `> N`. Non-existent anchors (`N < 1` or `N > currentVersion`) and unauthorized callers receive `404 Not Found`.

## 5. Consequences & Trade-offs

- **Positive:** Closes `WORK-FEAT-755`, `WORK-FEAT-756`, and `WORK-FEAT-758` with live PostgreSQL 18 + forced RLS + HTTP host evidence, and codifies `WORK-AMB-716` disclosure semantics for observation hierarchy, history, and encounter-scoped reads.
- **Negative / Trade-offs:** Group writes perform bounded ancestor walks in PostgreSQL before commit; Workspace UI (`ObservationView.vue`) must preserve `@<version>` anchors in transport requests and render group containers without scalar correction inputs.

## 6. Implementation & Verification

- **Kernel Domain & Persistence:** `Observation.RecordGroup(...)`, `ObservationGroupCommandHandler`, `ObservationGroupMultiAggregateRule`, `ClinicalEncounterConfigurations`, EF Core migration `20270102145103_AddObservationGroupsAndPersistedEncounters` with `EnableTenantIsolation` forced RLS, and `KernelObservationHierarchyRecords`.
- **Kernel HTTP API & Workspace UI:** `KernelObservationEndpoints`, `KernelObservationHierarchyEndpoints`, `KernelObservationContracts`, `observations.transport.ts`, `useObservationHierarchy.ts`, `ObservationGroupHierarchySection.vue`, `ObservationRevisionAnchorBar.vue`, `ObservationSummaryList.vue`, and `ObservationView.vue`.
- **Verification:** `tests/Cadence.UnitTests/Kernel/ObservationParityTests.cs`, live PostgreSQL 18 + HTTP host tests in `tests/Cadence.IntegrationTests/Kernel/KernelObservationHierarchyHostPostgresTests.cs`, and `apps/web/tests/views/ObservationView.spec.ts`.

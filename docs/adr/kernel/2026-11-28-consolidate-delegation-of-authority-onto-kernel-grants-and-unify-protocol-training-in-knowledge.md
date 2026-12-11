# ADR-KERNEL-20261128-consolidate-delegation-of-authority-onto-kernel-grants-and-unify-protocol-training-in-knowledge: Consolidate Delegation of Authority onto Kernel Grants and Unify Protocol Training in Knowledge

- **ID:** ADR-KERNEL-20261128-consolidate-delegation-of-authority-onto-kernel-grants-and-unify-protocol-training-in-knowledge
- **Date:** 2026-11-28
- **Last-Revised:** 2026-12-01
- **Status:** Superseded
- **Category:** kernel
- **Scope:** Atlas
- **GxP-Impact:** USDM/DDF
- **Supersedes:** None
- **Superseded-By:** ADR-PLATFORM-20261201-product-taxonomy-and-branding
- **Amends:** None
- **Related-ADRs:** ADR-2251, ADR-2455
- **Enforced-By:** Process

> [!NOTE]
> **Superseded on 2026-12-01.** Atlas and Blueprint use in-process public Core contracts for grants and qualifications in the platform host. The historical CtmsKernelTrustClient route and inter-service trust-client wiring are retired as target architecture. Verified backfill and retained archive evidence remain required for legacy migration. Current authority is recorded in [ADR-PLATFORM-20261201-product-taxonomy-and-branding](../platform/2026-12-01-product-taxonomy-and-branding.md).

- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-SYS-192, PRD-TRN-001, PRD-TRN-002, PRD-TRN-003, PRD-TRN-004

---

## 1. Context & Problem Statement

Site-staff Delegation of Authority (DoA) and protocol training qualification were previously split across three parallel persistence models:

1. **Duplicate Delegation Ledgers:** `apps/ctms` (`ctms.ctms_delegations`, `ctms.ctms_training_qualifications`) and `apps/knowledge` (`knowledge.knowledge_delegations`) maintained standalone delegation and training tables alongside the Clinical Kernel authority ledger (`kernel.grants`, `kernel.qualification_evidence`, `kernel.qualification_requirements`).
2. **Disconnected Execution Enforcement:** Downstream clinical actions (such as eCRF sign-off in `apps/execution_forms`) could not rely on a single bitemporal authority evaluator (`IAuthorityEvaluator`) when site delegations and training completions lived outside Kernel grants and qualification evidence (`PRD-SYS-001`, `PRD-SYS-192`).
3. **Fragmented Training Lifecycle:** Protocol training curriculum authoring, reader acknowledgment, 21 CFR Part 11 electronic signature attestation (`PRD-TRN-001`, `PRD-TRN-002`, `PRD-TRN-003`, `PRD-TRN-004`), Kernel qualification evidence recording, and eTMF Zone 05.02.04 certificate filing were split across separate service endpoints and UI views.

## 2. Decision Drivers & Constraints

- **Single Bitemporal Source of Authority (`K004`, `PRD-SYS-001`):** Kernel grants (`with_grant_option`, `delegated_by_grant_id`, bitemporal effect windows, and qualification gates) must be the sole system of record for site-staff authority, delegation chains, and capability enforcement.
- **21 CFR Part 11 & ICH E6(R3) Traceability (`PRD-SYS-192`, `PRD-TRN-001`–`PRD-TRN-004`):** Delegating authority, revoking grants, and attesting protocol training completion require step-up electronic signature tokens, reason-for-change capture, immutable audit trails, and masked explanation nodes (`INodeVisibility`) on 403 authorization denials.
- **Clean Bounded-Context Ownership:** `apps/knowledge` owns protocol training curricula, reader modules, assignments, and eTMF certificate generation while recording resulting `QualificationEvidence` into the Clinical Kernel; `apps/ctms` projects live DoA logs from Kernel trust APIs without maintaining shadow tables.

## 3. Options Considered

### Option 1: Kernel Trust Endpoints as Single Authority Ledger + Unified Knowledge Training Pipeline (Selected)

- **Overview:** Expose `/api/v1/kernel/roles`, `/grants`, `/delegations`, `/qualification-requirements`, `/qualifications`, and `/authority/explain` via `KernelTrustEndpoints` and `KernelTrustReader` (`IKernelTrustReader`), guarded by tenant/study/site scope checks and `ProductFamilyGuardMiddleware`. Retire `ctms.ctms_delegations`, `ctms.ctms_delegation_periods`, `ctms.doa_delegation_records`, `ctms.doa_delegation_periods`, `knowledge.DelegationRecords`, and `knowledge.delegation_record_periods` via EF Core migrations (`20261128061949_RetireStandaloneDoaTables` and `20261128062100_ConsolidateTrainingAndRetireDelegations`) only after performing a verified backfill into `ctms.ctms_doa_task_endorsements` + `ctms.ctms_doa_task_endorsement_periods` (`KT001`) and a retained, queryable archive in `knowledge.archived_duty_endorsements` (`KA001`) + `knowledge.archived_duty_endorsement_periods` (`KT001`, exposed at `GET /api/v1/training/archived-duty-endorsements`), failing closed with SQLSTATE `KD001` if row counts, sign-off hashes, or bitemporal periods fail to reconcile. Route CTMS DoA projections and mutations through `CtmsKernelTrustClient`, enforce eCRF sign-off capability and qualification gates via Kernel authority evaluation in `ExecutionFormModule`, and unify training curriculum authoring, module reading, Part 11 signing, Kernel qualification evidence recording, and eTMF 05.02.04 certificate ingestion in `apps/knowledge` and `apps/web`.
- **Pros:**
  - Eliminates split-brain DoA and qualification state across Kernel, CTMS, Knowledge, and Execution Forms.
  - Enforces training prerequisites directly on Kernel capability checks (`IAuthorityEvaluator`) with visibility-masked `ProblemExplanation` diagnostics on denial.
  - Consolidates staff and Study Hub training workflows onto a single accessible console (`StudyTrainingView`, `CtmsDelegationSection`, and `TrainingSelectorHeader`).
- **Cons:**
  - Requires coordinated inter-service HTTP trust clients (`CtmsKernelTrustClient`, `TrainingTrustClients`) and OpenAPI wire-type schema transformation (`KernelWireTypesOpenApiTransformer`) for strongly typed Kernel value structs.

### Option 2: Bidirectional Event Synchronization Between CTMS, Knowledge, and Kernel Tables

- **Overview:** Retain standalone DoA and training tables in CTMS and Knowledge and synchronize mutations asynchronously with `kernel.grants` and `kernel.qualification_evidence`.
- **Pros:**
  - Preserves legacy per-service EF Core table schemas in CTMS and Knowledge.
- **Cons:**
  - Introduces eventual-consistency windows where revoked delegations or expired training remain active in downstream services, violating fail-closed GxP authority invariants.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Retiring shadow DoA tables and routing all role grants, sub-delegations, qualification requirements, and qualification evidence through the Clinical Kernel guarantees immediate, bitemporally auditable fail-closed enforcement across CTMS, Knowledge, Execution Forms, and Clinical Canvas surfaces.

## 5. Consequences & Trade-offs

- **Positive Impact:** Every site delegation, revocation, training requirement, and signed training completion is evaluated from a single Kernel authority graph (`PRD-SYS-001`, `PRD-TRN-001`–`PRD-TRN-004`), shrinking architectural baseline exemptions in `Cadence.Apps.Ctms` and `Cadence.Apps.Knowledge` while keeping OpenAPI specs (`kernel`, `ctms`, `knowledge`, `execution_forms`) and schema docs synchronized.
- **Negative Impact / Technical Debt:** CTMS DoA read/write endpoints depend on Kernel trust HTTP availability in distributed deployments.
- **Mitigation Strategy:** Typed HTTP clients with deterministic in-memory test doubles (`InMemoryCtmsKernelTrustClient`, `InMemoryKernelTrainingTrustClient`, `InMemoryEtmfTrainingIngestClient`), PostgreSQL migration and tenant-isolation integration tests, and architecture sentinel checks verify contract parity.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel`, `packages/security`, `packages/telemetry`, `apps/ctms`, `apps/knowledge`, `apps/execution_forms`, `apps/web`, `docs/openapi/`, `docs/api/`, `docs/schema/`, and `docs/adr/kernel/`.
- **Verification Plan:** Verified via `KernelTrustAndTrainingConsolidationTests`, `DoaEndpointsTests`, `DelegationSignOffAuthorityTests`, `TrainingEndpointsTests`, `ExecutionFormModuleTests`, `CtmsStudySiteScopePostgresTests`, `StandaloneTenantIsolationPostgresTests`, `apps/web` Vitest suites, Playwright accessibility E2E suites, and `pnpm cadence check`.

## 7. Addendum (2026-12-11): Sign-Off Coordination & Persistent Attempt Identifier

- **Schema Change (`20261211225352_AddDoaSignOffAttempt`):** Added a non-nullable `SignOffAttempt` (`bigint`, default `0`) column to `ctms.ctms_doa_task_endorsements`.
- **Idempotency & Reconciliation:** `DoaMutationService.SignOffDelegationAsync` includes `SignOffAttempt` in the Kernel sign-off idempotency key (`ctms-doa-signoff:{endorsementId}:{nextVersion}:{attempt}`), coordinates local persistence and failure compensation under a per-endorsement PostgreSQL session advisory lock (`pg_advisory_lock`), reconciles the committed endorsement row before issuing any compensating revoke (so a losing concurrent request or a post-commit error never revokes an active committed grant), and atomically advances `SignOffAttempt` only after a confirmed compensating revoke so fresh-context retries succeed with a single active grant without requiring an unrelated endorsement edit.
- **Verification:** Covered by `CtmsKernelTrustClientAndDoaSignOffTests` (unit/fresh-context retry and post-commit timeout replay) and `KernelTrustContractAndDoaSignOffPostgresTests` (concurrent same-version PostgreSQL sign-off race and uncertain post-commit failure reconciliation).


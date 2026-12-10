# ADR-KERNEL-20261210-scoped-idempotency-and-semantic-payload-canonicalization: Scoped Idempotency Keys, Semantic Payload Canonicalization, and Receipt Preservation

- **ID:** ADR-KERNEL-20261210-scoped-idempotency-and-semantic-payload-canonicalization
- **Date:** 2026-12-10
- **Last-Revised:** 2026-12-10
- **Status:** Accepted
- **Category:** kernel
- **Scope:** Core
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-KERNEL-20261209-context-bound-fail-closed-protocol-conformance-gate
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/Commands/SemanticPayloadCanonicalizerTests.cs, tests/Cadence.IntegrationTests/Kernel/KernelStudyIdempotencyConformancePostgresTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, `K-TX-3`, and `CORE-FEAT-704` (BC-01 Study Definition and Review), regulated clinical write commands must reconcile retries after network or acknowledgment loss without duplicating clinical records, silently diverging on semantically different payloads, or disclosing prior receipts to revoked callers.

Previously, `kernel.idempotency_records` was keyed only by `(tenant_id, idempotency_key)` and hashed raw JSON serialization of the command record. That left four parity and GxP integrity gaps:

1. **Incomplete idempotency scope:** Two different delegated OAuth/SMART clients, sponsors, studies, or command types within the same tenant could collide on the same idempotency key.
2. **Non-canonical request hashing:** Equivalent semantic payloads differing only in JSON key order, whitespace, Unicode normalization form (NFD vs. NFC), or exact decimal formatting (`10.0` vs. `10`) produced false `409` conflicts, while omission versus explicit `null` on optional properties (such as `ReasonDetail`) could not be distinguished.
3. **Receipt loss on replay:** Replayed `CommandResult<TResult>` responses did not preserve the original commit timestamp (`RecordedAt`) and provenance `ActivityId` from `kernel.idempotency_records`, preventing HTTP endpoints from returning the original receipt after acknowledgment loss.
4. **Revoked-caller disclosure risk:** Replay lookup must strictly execute after `IAuthorizer.AuthorizeAsync` confirms current caller authority so a revoked caller cannot probe or recover a prior receipt.

## 2. Decision Drivers & Constraints

- **Driver 1 (21 CFR Part 11 / ALCOA+):** Every write receipt (`RecordedAt`, `ActivityId`) must be immutable and faithfully reproduced on authorized idempotent replay without advancing timestamps or writing duplicate audit/provenance entries.
- **Driver 2 (Delegated Multi-Client Isolation):** Sponsor-scoped and study-scoped APIs invoked by delegated OAuth/SMART clients must isolate idempotency keys by `(TenantId, SponsorId, StudyId, DelegatedClientId, CommandType, IdempotencyKey)` while preserving forced PostgreSQL tenant RLS (`kernel.idempotency_records`).
- **Driver 3 (Semantic Determinism):** Request digests must be invariant to non-semantic wire formatting (key order, whitespace, NFC/NFD Unicode, exact decimal scale, transport/server metadata such as `idempotencyKey`, `fileName`, `correlationId`, `recordedAt`, `activityId`) while remaining sensitive to semantic intent (ordered sequences, omission vs. explicit `null`, and substantive field values).
- **Driver 4 (Fail-Closed Authorization):** Current caller authorization (`IAuthorizer.AuthorizeAsync`) must gate replay lookup so revoked callers receive `403 Forbidden` with zero receipt disclosure.

## 3. Options Considered

### Option 1: Keep `(tenant_id, idempotency_key)` and add endpoint-local replay checks

- **Overview:** Leave `kernel.idempotency_records` unchanged and perform client/study scoping and canonicalization only in `KernelStudyImportEndpoints`.
- **Pros:**
  - ✅ No database migration required.
- **Cons:**
  - ❌ Violates kernel command pipeline uniformity (`K-TX-3`); other study/protocol commands (`ForkProtocolVersion`, `ReviseProtocolDraft`, `ImportProtocolDraft`) would remain unscoped and non-canonical.
  - ❌ Cannot enforce composite uniqueness atomically inside the PostgreSQL commit transaction.

### Option 2: Pipeline-wide `ISemanticPayloadCanonicalizer`, additive scoped composite PK migration, and receipt-preserving replay after authorization (Selected)

- **Overview:** Introduce `ISemanticPayloadCanonicalizer` (`SemanticPayloadCanonicalizer`) in the kernel command pipeline, extend `kernel.idempotency_records` via an additive EF Core migration to composite PK `(tenant_id, sponsor_id, study_id, delegated_client_id, command_type, idempotency_key)` with `ValueGeneratedNever()` and deterministic defaults (`Guid.Empty`, `""`), preserve `RecordedAt` and `ActivityId` on `IdempotentOutcome` and `CommandResult<TResult>`, and execute `FindPriorOutcomeAsync` strictly after `IAuthorizer.AuthorizeAsync`.
- **Pros:**
  - ✅ Enforces `CORE-FEAT-704` uniformly across all kernel write commands in a single atomic PostgreSQL transaction.
  - ✅ Additive migration preserves existing rows (defaulting `sponsor_id`/`study_id` to `Guid.Empty` and `delegated_client_id` to `""`) and preserves forced PostgreSQL tenant RLS and insert-only triggers.
  - ✅ Guarantees zero receipt disclosure to revoked callers.
- **Cons:**
  - ❌ Requires an additive PK migration on `kernel.idempotency_records` and explicit `ValueGeneratedNever()` configuration so EF Core does not auto-generate GUIDs for default `Guid.Empty` scope components.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 satisfies all five canonical assertions of `CORE-FEAT-704` at the kernel command pipeline boundary, eliminates endpoint-level drift, preserves forced tenant RLS and insert-only GxP immutability on `kernel.idempotency_records`, and integrates seamlessly with `RegisterStudyWithInitialProtocol` (`CORE-FEAT-701`) and protocol amendment commands (`CORE-FEAT-703`).

## 5. Consequences & Trade-offs

- **Positive Impact:** All kernel commands gain deterministic semantic payload hashing, delegated client/sponsor/study idempotency isolation, original receipt preservation on replay, and fail-closed authorization before replay disclosure.
- **Negative Impact / Technical Debt:** Callers that omit `SponsorId`, `StudyId`, or `DelegatedClientId` fall back to sentinel values (`Guid.Empty` and `""`) in the composite primary key; HTTP endpoints must populate `CommandMetadata` accurately when delegated client identity is present.
- **Mitigation Strategy:** `IdempotencyScopeResolver` extracts `SponsorId` and `StudyId` from `CommandMetadata` with automatic fallback to strongly typed command properties, and live PostgreSQL integration tests verify both direct and delegated-client isolation, `HasPendingModelChanges() == false`, and forced tenant RLS.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Commands/ISemanticPayloadCanonicalizer.cs`
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Commands/CommandResult.cs`
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Commands/IKernelCommandSender.cs`
  - `packages/kernel/src/Cadence.Kernel.Application/Commands/SemanticPayloadCanonicalizer.cs`
  - `packages/kernel/src/Cadence.Kernel.Application/Commands/KernelCommandPipeline.cs`
  - `packages/kernel/src/Cadence.Kernel.Application/Commands/Ports.cs`
  - `packages/kernel/src/Cadence.Kernel.Persistence/Commands/CommandRecords.cs`
  - `packages/kernel/src/Cadence.Kernel.Persistence/Configurations/CommandRecordConfigurations.cs`
  - `packages/kernel/src/Cadence.Kernel.Persistence/Commands/KernelCommandTransaction.cs`
  - `packages/kernel/src/Cadence.Kernel.Persistence/Migrations/20261210185609_AddScopedIdempotencyRecordKey.cs`
- **Verification Plan:**
  - Unit tests in `tests/Cadence.UnitTests/Kernel/Commands/SemanticPayloadCanonicalizerTests.cs` verify NFC Unicode normalization, exact decimal normalization, omission vs. explicit `null` distinction, ordered sequence preservation, fixed key ordering, and transport/server metadata exclusion.
  - Live PostgreSQL 18 integration tests in `tests/Cadence.IntegrationTests/Kernel/KernelStudyIdempotencyConformancePostgresTests.cs` and `tests/Cadence.IntegrationTests/Kernel/KernelCommandPipelinePostgresTests.cs` verify original receipt preservation (`RecordedAt`, `ActivityId`), `409 Conflict` on semantic mismatch, delegated client isolation, `403 Forbidden` with zero disclosure for revoked callers, forced tenant RLS, insert-only protection, and zero pending EF Core model changes.

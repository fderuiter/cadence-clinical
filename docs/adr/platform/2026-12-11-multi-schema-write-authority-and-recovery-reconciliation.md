# ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation: Unified Write-Authority Transaction Port and Self-Registered Multi-Schema Recovery Reconciliation

- **ID:** ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation
- **Date:** 2026-12-11
- **Last-Revised:** 2026-12-11
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2490, ADR-PLATFORM-20261202-gxp-product-audited-write-transaction, ADR-PLATFORM-20261210-per-schema-typed-merkle-audit-and-multi-schema-verifier
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/MultiSchemaRecoveryQualificationPostgresTests.cs, scripts/run-annex11-recovery-rehearsal.sh, tests/architecture/Cadence.Architecture.Tests.csproj
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Monotonic recovery-epoch write-authority fencing (`CORE-FEAT-755`, `PLAT-NFR-703`) and isolated candidate recovery reconciliation (`CORE-FEAT-753`, `CORE-FEAT-754`) previously covered only `kernel.*` tables. Meanwhile, all 8 GxP clinical products (`allocate`, `assure`, `atlas`, `beacon`, `blueprint`, `folio`, `lens`, `vigil`) and `core` persisted clinical audit trails (`<schema>.audit_log_entries`), Part 11 electronic signature receipts (`core.electronic_signature_receipts`), and single-use consumed step-up tokens (`core.consumed_signature_tokens`) via `GxPProductWriteTransaction` without:

1. Enlisting the transaction in `IKernelWriteAuthorityGuard` or attaching `KF001` epoch-fencing database triggers to `core.*` and product `audit_log_entries` tables.
2. Capturing per-schema audit watermarks or Part 11 signature receipt watermarks in `BackupManifest` and reconciling them across isolated candidate restores (`CORE-NFR-704`, `CORE-NFR-710`).
3. Preserving `Allocate`'s `RESTRICTIVE` blinding isolation barrier (`PLAT-UNIQUE-002`) during multi-schema recovery capture and reconciliation.

## 2. Decision Drivers & Constraints

- **Unified Write-Authority Fencing (`CORE-NFR-704`, `PRD-SYS-001`):** A surviving stale writer after failover must be deterministically rejected with `KF001` / `WriteAuthorityFencedException` / HTTP 409 Conflict across `kernel`, `core`, and all 8 product schemas without leaking internal schema or trigger metadata.
- **Zero Cross-Schema SQL Joins (`PLAT-UNIQUE-001`):** Recovery capture and reconciliation must execute independent single-schema queries per participant and correlate Part 11 signature receipts to verified audit references strictly in application memory.
- **Part 11 / ALCOA+ End-to-End Reconstruction (`CORE-NFR-710`, `PRD-SYS-003`):** Every restored `core.electronic_signature_receipts` row must pass `gxp-esig-v2` HMAC-SHA256 verification, match a persisted `core.consumed_signature_tokens` row, and link to a verified audit entry; any one-byte tamper or missing schema must deterministically block activation.
- **Blinding Isolation (`PLAT-UNIQUE-002`, `K-AUTH-4`, `K-SCOPE-1`):** `kernel.enforce_write_authority_epoch()` must be `SECURITY DEFINER SET search_path = pg_catalog` so `cadence_allocate_role` can execute fencing triggers without `kernel` schema grants, while `Allocate`'s `RESTRICTIVE` `allocate_blinding_role_barrier` RLS and `23000` append-only triggers remain untouched and non-blinded callers receive withheld/redacted summaries.
- **Frozen Product Migrations & Dual Runtime Parity:** Multi-schema `KF001` triggers must be installed via an idempotent additive Kernel DDL migration and runtime helper without altering frozen `Folio` migrations or product EF Core snapshots, and both Host (`Cadence.Kernel.Persistence` + `Cadence.Core.GxP`) and Native AOT CLI (`Cadence.Cli`) must enforce identical semantics.

## 3. Options Considered

### Option 1: Per-product custom fencing & cross-schema SQL reconciliation queries

- **Overview:** Add bespoke epoch-check interceptors to each product and write a single SQL join across `core.electronic_signature_receipts` and product `audit_log_entries`.
- **Cons:**
  - ❌ Violates `PLAT-UNIQUE-001` (cross-schema SQL joins) and `PLAT-UNIQUE-002` (leaks `allocate` blinding scope).
  - ❌ High drift risk across 8 products and requires modifying frozen product migrations.

### Option 2: Unified `IKernelWriteAuthorityGuard.EnforceOnTransactionAsync`, additive idempotent `KF001` triggers, and self-registering `IRecoverySchemaParticipant` (Selected)

- **Overview:** Extend `IKernelWriteAuthorityGuard` with `EnforceOnTransactionAsync(DbConnection, DbTransaction, CancellationToken)` invoked automatically inside `GxPProductWriteTransaction.PersistAuditedChangesAsync`, map `WriteAuthorityFencedException` to RFC 9457 HTTP 409 via `WriteAuthorityFencedExceptionHandler`, install idempotent `KF001` triggers via `MultiSchemaRecoveryFencingSql` + additive Kernel migration, and auto-register `PostgresGxPRecoverySchemaParticipant<TContext>` (in `AddGxPProductPostgres<TContext>`) and `CoreSignatureRecoveryParticipant` (in `AddCoreGxPDurableSignatureTokens`) with Native AOT parity in `CliMultiSchemaRecoveryRunner`.
- **Pros:**
  - ✅ Single transaction-enlisted fencing port automatically covers every GxP product and Core write.
  - ✅ Zero cross-schema SQL joins, zero frozen migration changes, and full `Allocate` blinding isolation.
  - ✅ Closes `CORE-NFR-704` (3/3) and `CORE-NFR-710` (5/5) with live PostgreSQL 18 qualification in `scripts/run-annex11-recovery-rehearsal.sh`, advancing `CORE-AMB-710` design-basis failure qualification.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Key Architectural Contracts:**
  - `IKernelWriteAuthorityGuard.EnforceOnTransactionAsync` + `GxPProductWriteTransaction` + `WriteAuthorityFencedExceptionHandler` (HTTP 409 `K.Recovery.WriteAuthorityFenced`, redacted detail).
  - `MultiSchemaRecoveryFencingSql` + `20261211120000_AddMultiSchemaRecoveryFencingTriggers` (`SECURITY DEFINER SET search_path = pg_catalog` + `GRANT EXECUTE ... TO PUBLIC`).
  - `IRecoverySchemaParticipant`, `SchemaAuditWatermark`, `SignatureReceiptWatermark`, `SchemaReconciliationSummary`, `VerifiedSchemaAuditReference` in `Cadence.Kernel.Abstractions.Recovery`, signed into canonical `BackupManifest` HMAC-SHA256 payloads.
  - `PostgresGxPRecoverySchemaParticipant<TContext>`, `CoreSignatureRecoveryParticipant`, and Native AOT `CliMultiSchemaRecoveryRunner`.

## 5. Consequences & Trade-offs

- **Positive:** Stale writers are fenced at both application transaction enlistment and PostgreSQL trigger layers across all 11 governed Core/product tables; candidate restores fail closed on any missing schema, truncated audit chain, broken HMAC receipt, or missing consumed signature token.
- **Trade-offs:** Operators restoring candidate databases with `core.*` or product schemas must bind `cadence.writer_epoch` matching `kernel.recovery_epochs` inside restore transactions, and non-blinded recovery operators receive withheld summaries for `allocate` until an authorized blinded operator reconciles blinded watermarks.

## 6. Implementation & Verification

- **Contracts & Fencing:** `packages/kernel/src/Cadence.Kernel.Abstractions/Recovery/RecoveryContracts.cs`, `RecoveryCanonicalSigner.cs`, `packages/kernel/src/Cadence.Kernel.Persistence/Recovery/KernelWriteAuthorityGuard.cs`, `RecoveryEpochSql.cs`, `packages/database/src/GxPProductWriteTransaction.cs`, `WriteAuthorityGuardOptionsExtension.cs`.
- **Self-Registering Participants & CLI Parity:** `platform/core/Cadence.Core.GxP/Recovery/PostgresGxPRecoverySchemaParticipant.cs`, `CoreSignatureRecoveryParticipant.cs`, `Modules/GxPProductPostgres.cs`, `Security/GxPProductSignatures.cs`, `packages/cli/src/Services/Recovery/CliMultiSchemaRecoveryRunner.cs`.
- **Live PostgreSQL 18 Qualification:** `tests/Cadence.IntegrationTests/Kernel/MultiSchemaRecoveryQualificationPostgresTests.cs` executed directly and via `scripts/run-annex11-recovery-rehearsal.sh` against PostgreSQL 18 (`CORE-NFR-704` 3/3, `CORE-NFR-710` 5/5, `CORE-AMB-710` design-basis failure scope).

# ADR-PLATFORM-20261215-durable-product-write-receipts-and-recovery-gate: Durable Kernel Product Write-Receipt Ledger and End-to-End Host + CLI Recovery Gate

- **ID:** ADR-PLATFORM-20261215-durable-product-write-receipts-and-recovery-gate
- **Date:** 2026-12-15
- **Last-Revised:** 2026-12-15
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation
- **Related-ADRs:** ADR-2490, ADR-PLATFORM-20261202-gxp-product-audited-write-transaction, ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation, ADR-PLATFORM-20261212-unified-kernel-runtime-governance
- **Enforced-By:** tests/Cadence.IntegrationTests/Kernel/MultiSchemaRecoveryQualificationPostgresTests.cs, tests/Cadence.UnitTests/Kernel/Recovery/ProductWriteReceiptRecoveryGateTests.cs, scripts/run-annex11-recovery-rehearsal.sh, tests/architecture/Cadence.Architecture.Tests.csproj
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

`ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation` unified `KF001` write-authority epoch fencing across `core` and all 8 product schemas and introduced in-memory `ProductWriteReceipt` reconciliation contracts (`CORE-NFR-704` at 2/3 assertions). However, two gaps remained before `CORE-NFR-704` could graduate to `Implemented` (3/3):

1. **Durable receipt persistence during live product writes:** `GxPProductWriteTransaction.PersistAuditedChangesAsync` persisted `<schema>.audit_log_entries` without atomically recording a durable, immutable write-receipt ledger entry in `kernel` inside the same database transaction.
2. **Production Host + CLI recovery gate integration:** Neither `KernelRecoveryReconciler` (Host) nor `CliRecoveryReconcilerService` (Native AOT CLI) read durable product write receipts or blocked candidate activation when a committed receipt lacked a matching verified audit transition or when a non-blinded caller attempted to reconcile blinded `allocate` receipts.

## 2. Decision Drivers & Constraints

- **Atomic Zero-RPO Enlistment (`CORE-NFR-704`, `PLAT-NFR-703`):** Every audited product write committed via `GxPProductWriteTransaction.PersistAuditedChangesAsync` must enlist receipt insertion on the exact same `DbConnection` and `DbTransaction` so any fault (`BeforeSave`, `AfterSaveBeforeSigEnlist`, `AfterSigEnlistBeforeCommit`) or `KF001` stale-writer rejection rolls back both the product audit entry and its receipt with zero orphans.
- **Append-Only Immutability & Write-Authority Fencing (`KA001`, `KF001`):** `kernel.product_write_receipts` must enforce forced Tenant RLS (`EnableTenantIsolation`), `KA001` insert-only immutability (`InsertOnlySql`), and `KF001` epoch fencing (`RecoveryEpochSql.FencedTables` + `MultiSchemaRecoveryFencingSql.GovernedTables` covering all 12 governed tables).
- **Zero Cross-Schema SQL Joins (`PLAT-UNIQUE-001`):** Receipt reads execute solely against `kernel.product_write_receipts`, product audit reads execute solely against each participant's `<schema>.audit_log_entries`, and reconciliation correlates them strictly in application memory.
- **Allocate Blinding Isolation (`PLAT-UNIQUE-002`, `K-AUTH-4`, `K-SCOPE-1`):** `kernel.product_write_receipts` enforces a `RESTRICTIVE` PostgreSQL RLS policy (`product_write_receipts_blinding_barrier`) requiring `current_setting('cadence.blinding_scope', true) = 'allocate'` to read `allocate` rows. Non-blinded reconcilers detect blinded receipt presence solely via a `SECURITY DEFINER` boolean-only probe (`kernel.has_blinded_product_write_receipts()`) and fail closed with `RedactedBlindingAuthorityRequired` without leaking identifiers or counts.
- **No Frozen Migration Edits & Dual Runtime Parity:** All DDL is delivered via an additive Kernel EF Core migration (`AddKernelProductWriteReceipts`) with identical Host (`KernelRecoveryReconciler`) and Native AOT CLI (`CliRecoveryReconcilerService`) enforcement and machine-readable Annex 11 rehearsal gating.

## 3. Options Considered

### Option 1: Per-product receipt tables in each product schema

- **Overview:** Add a `product_write_receipts` table to each of the 8 product DbContexts.
- **Cons:**
  - ❌ Violates frozen product migration constraints (notably `Folio`) and multiplies DDL/RLS maintenance across 8 schemas.
  - ❌ Complicates single-source durable receipt verification during recovery.

### Option 2: Unified `kernel.product_write_receipts` ledger with transaction-enlisted `IProductWriteReceiptWriter` and Host + CLI recovery gate (Selected)

- **Overview:** Add `kernel.product_write_receipts` in `Cadence.Kernel.Persistence` (forced Tenant RLS, `RESTRICTIVE` `allocate` blinding RLS, `KA001` immutability, `KF001` fencing, unique natural key `(tenant_id, schema_name, entity_name, entity_id, version_index, block_hash)` with `ON CONFLICT DO NOTHING`), capture pending receipts from `GxPAuditInterceptor` per `DbContext`, flush them atomically inside `GxPProductWriteTransaction.PersistAuditedChangesAsync` via `IProductWriteReceiptWriter` wired in `CadenceDatabaseExtensions.RegisterCadencePostgresDbContext`, and enforce durable receipt reconciliation inside both `KernelRecoveryReconciler` and `CliRecoveryReconcilerService`.
- **Pros:**
  - ✅ Zero frozen product migration edits and zero cross-schema SQL joins.
  - ✅ Automatic atomic enlistment for every GxP product using `GxPProductWriteTransaction`.
  - ✅ Closes `CORE-NFR-704` (3/3 assertions) with live PostgreSQL 18 Host + CLI proof gated in `scripts/run-annex11-recovery-rehearsal.sh`.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Key Architectural Contracts:**
  - `IProductWriteReceiptWriter` and `IProductWriteReceiptReader` in `Cadence.Kernel.Abstractions.Recovery`, plus `ReconciliationReport.ProductWriteReceiptOutcomes` and certificate `VerifiedReceipts` accounting in `RecoverySharedLogic.BuildReconciliationResult`.
  - `kernel.product_write_receipts` table (`20261217203038_AddKernelProductWriteReceipts`), `ProductWriteReceiptSql` (`RESTRICTIVE` blinding RLS + `kernel.has_blinded_product_write_receipts()`), and `PostgresProductWriteReceiptStore`.
  - `PendingProductWriteReceipts`, `ProductWriteReceiptWriterOptionsExtension`, `GxPAuditInterceptor`, `GxPProductWriteTransaction`, and `CadenceDatabaseExtensions.RegisterCadencePostgresDbContext`.
  - Production Host (`KernelRecoveryReconciler`) and Native AOT CLI (`CliRecoveryReconcilerService` + `CliMultiSchemaRecoveryRunner.Receipts`) fail-closed reconciliation gate with redacted Markdown output.

## 5. Consequences & Trade-offs

- **Positive:** Every committed GxP product write—both interceptor-audited `IGxPAuditable` mutations and direct `IGxPMerkleAuditService<TContext>` (`PostgresGxPMerkleAuditService<TContext>.AppendAsync`) audit appends—leaves a tamper-evident, tenant- and blinding-isolated receipt in `kernel.product_write_receipts`. Candidate restores cannot obtain a signed `ReconciliationCertificate` if any committed product receipt is missing, tampered, or belongs to an unregistered/unauthorized blinded schema.
- **Host Composition Enforcement:** `ProductWriteReceiptWriterStartupCheck` (registered by `AddGxPProductPostgres<TContext>`) refuses to start hosts outside `Development`/`Testing` that register PostgreSQL GxP schemas without an `IProductWriteReceiptWriter`, preventing silent receipt omission.
- **Whole-Tenant Reconciliation Scope & Bounded Memory:** `KernelRecoveryReconciler` certifies whole-tenant recovery activation (unlocking global `kernel.recovery_epochs` advancement) and therefore runs in the all-products `Platform.Host` (or via the `cadence gxp recovery` CLI); any unregistered schema with committed receipts fails closed with a single schema-level blocking reason without loading its rows. Registered schemas are reconciled via keyset-paginated per-schema batch streaming (`StreamBatchesForTenantSchemaAsync`, default batch size 1000) so memory remains bounded regardless of study history.
- **Pre-Upgrade Coverage Boundary:** `kernel.product_write_receipts` begins empty when migration `20261217203038_AddKernelProductWriteReceipts` is applied, so receipt reconciliation only detects loss of product writes committed after the ledger became active. Both Host and CLI reconcilers record the earliest visible `recorded_at_utc` in `ReconciliationReport.ProductWriteReceiptLedgerCoverageStartUtc` (and in the Markdown report) so operators and auditors can see the exact post-upgrade coverage lower bound.
- **Trade-offs:** Operators reconciling candidates containing `allocate` receipts must hold `CanAccessBlindedScope` authority; non-blinded operators are deterministically blocked with `RedactedBlindingAuthorityRequired` without exposing blinded identifiers, counts, or timestamps.

## 6. Implementation & Verification

- **Contracts & Ledger:** `packages/kernel/src/Cadence.Kernel.Abstractions/Recovery/ProductWriteReceiptContracts.cs`, `RecoveryContracts.cs`, `RecoverySharedLogic.cs`, `packages/kernel/src/Cadence.Kernel.Persistence/Recovery/ProductWriteReceiptSql.cs`, `PostgresProductWriteReceiptStore.cs`, `Migrations/20261217203038_AddKernelProductWriteReceipts.cs`.
- **Atomic Enlistment:** `packages/database/src/ProductWriteReceiptWriterOptionsExtension.cs`, `Audit/PendingProductWriteReceipts.cs`, `GxPAuditInterceptor.cs`, `GxPProductWriteTransaction.cs`, `CadenceDatabaseExtensions.cs`.
- **Host & CLI Gate:** `packages/kernel/src/Cadence.Kernel.Persistence/Recovery/KernelRecoveryReconciler.cs`, `packages/cli/src/Services/Recovery/CliRecoveryReconcilerService.cs`, `CliMultiSchemaRecoveryRunner.Receipts.cs`, `RecoveryJsonContext.cs`.
- **Verification:** `tests/Cadence.UnitTests/Kernel/Recovery/ProductWriteReceiptRecoveryGateTests.cs`, `tests/Cadence.IntegrationTests/Kernel/MultiSchemaRecoveryQualificationPostgresTests.cs`, and `scripts/run-annex11-recovery-rehearsal.sh` gating on `product-write-receipt-reconciliation.json`.

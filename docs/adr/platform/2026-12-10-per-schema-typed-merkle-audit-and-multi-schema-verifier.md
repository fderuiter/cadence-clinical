# ADR-PLATFORM-20261210-per-schema-typed-merkle-audit-and-multi-schema-verifier: Per-Schema Typed Merkle Audit, Advisory-Locked Chain Serialization, and Multi-Schema Durable Verification

- **ID:** ADR-PLATFORM-20261210-per-schema-typed-merkle-audit-and-multi-schema-verifier
- **Date:** 2026-12-10
- **Last-Revised:** 2026-12-10
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261202-gxp-product-audited-write-transaction
- **Enforced-By:** tests/Cadence.IntegrationTests/PlatformHost/PerSchemaMerkleAuditPostgresTests.cs, tests/Cadence.IntegrationTests/Allocate/AllocateBlindingIsolationPostgresTests.cs, tests/architecture/Cadence.Architecture.Tests.csproj
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

In `Cadence.Platform.Host`, `AssureModule` previously replaced the host-wide `IGxPMerkleAuditService` singleton with `PostgresGxPMerkleAuditService<AssureDbContext>`, routing all direct product audit calls across 6 products—including `Allocate` restricted emergency unblinding evidence—into `assure.audit_log_entries`. This violated schema-per-product isolation (`PLAT-UNIQUE-001`), `Allocate` blinding isolation (`PLAT-UNIQUE-002`), and 21 CFR Part 11 cryptographic audit chain requirements (`PRD-SYS-001`, `PRD-SYS-003`).

Compounding this:

1. `PostgresGxPMerkleAuditService<TContext>.Append` performed an unlocked read-then-insert with sync-over-async `.GetAwaiter().GetResult()`.
2. `GxPAuditInterceptor` and `PostgresGxPMerkleAuditService<TContext>` diverged on genesis `PredecessorHash` (`""` vs `"GENESIS"`) and `VersionIndex` semantics, causing deterministic `Status = "tampered"` false positives when both writers persisted to the same schema.
3. `PlatformDurableAuditVerifier` verified only `kernel.audit_entries` and `assure.audit_log_entries`, omitting 7 of 8 product schemas and Core.

## 2. Decision Drivers & Constraints

- **Schema & Blinding Isolation (`PLAT-UNIQUE-001`, `PLAT-UNIQUE-002`):** Zero cross-schema SQL joins; every product and Core must write exclusively to its own `<schema>.audit_log_entries` table with forced PostgreSQL RLS. `Allocate` audit reads/writes must remain under `cadence_allocate_role` + `RESTRICTIVE` RLS (`cadence.blinding_scope = 'allocate'`).
- **Concurrency & Fork Prevention (21 CFR Part 11):** Concurrent explicit audit appends and EF Core interceptor writes for the same `(schema, tenant_id, EntityName)` must serialize without deadlocks or chain forks, backed by a database uniqueness constraint.
- **Unified Single-Protocol Verification:** All writers must share one canonical genesis constant and cryptographic hash formula, and verification must traverse the linked list (`PredecessorHash -> BlockHash`) rather than `VersionIndex`.
- **Self-Registering Full Coverage:** Every product registered via `AddGxPProductPostgres<TContext>` and `CoreAuditDbContext` must automatically participate in platform-wide durable audit verification.

## 3. Options Considered

### Option 1: Keep a single host-wide `IGxPMerkleAuditService` writing to `assure.audit_log_entries`

- **Overview:** Retain centralized writes in `assure` and add concurrency locking only.
- **Pros:**
  - ✅ Minimal DI changes across products.
- **Cons:**
  - ❌ Violates `PLAT-UNIQUE-001` (schema-per-product isolation) and `PLAT-UNIQUE-002` (leaks `Allocate` unblinding evidence into `assure`).

### Option 2: Per-schema typed `IGxPMerkleAuditService<TContext>`, advisory-locked chain serialization, and self-registering `IGxPProductAuditVerifier` (Selected)

- **Overview:** Bind typed Merkle audit services and verifiers to each `GxPModuleDbContext` inside `AddGxPProductPostgres<TContext>`, add dedicated `CoreAuditDbContext` for `core.audit_log_entries`, serialize writes with transaction-scoped PostgreSQL advisory locks + unique index `UX_audit_log_entries_tenant_entity_predecessor`, unify `PredecessorHash -> BlockHash` verification, and fan out `PlatformDurableAuditVerifier` across all registered verifiers.
- **Pros:**
  - ✅ Restores strict per-schema isolation and `PLAT-UNIQUE-002` blinding boundaries.
  - ✅ Eliminates sync-over-async, chain races, and dual-writer false positives.
  - ✅ Automatically covers `kernel`, `core`, and all 8 product schemas with zero cross-schema SQL joins.
- **Cons:**
  - ❌ Requires additive unique-index migrations per product schema and a new `core` audit schema migration.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Key Architectural Contracts:**
  1. **Typed Per-Schema Port:** `IGxPMerkleAuditService<TContext>` (`AppendAsync`, `GetChainAsync`, `VerifyChainAsync`) is auto-registered by `AddGxPProductPostgres<TContext>`. Host-level `IGxPMerkleAuditService` binds to `CoreAuditDbContext` (`core.audit_log_entries`) when PostgreSQL is configured.
  2. **Advisory-Locked Serialization & Fork Constraint:** Both `PostgresGxPMerkleAuditService<TContext>` and `GxPAuditInterceptor.SavingChangesAsync` acquire `SELECT pg_advisory_xact_lock(hashtextextended(@lockKey, 0))` keyed by `${schema}|${tenantId:D}|${entityName}` (sorted deterministically by `EntityName` in `GxPAuditInterceptor`). `UX_audit_log_entries_tenant_entity_predecessor` on `(tenant_id, "EntityName", "PredecessorHash")` enforces fork-freedom at the storage layer (`23505`).
  3. **Canonical Chain Protocol:** `AuditLogEntry.GenesisPredecessorHash = ""` is canonical for all new writes (legacy `"GENESIS"` is accepted only during read-only verification of pre-existing rows). `GxPAuditChainVerifier` reconstructs each `(tenant_id, EntityName)` chain strictly via `PredecessorHash -> BlockHash`, flagging missing/duplicate genesis, forks, cycles, orphan rows, or recomputed hash mismatches as `Status = "tampered"`.
  4. **Multi-Schema Verification & Blinding Redaction:** `PlatformDurableAuditVerifier` invokes all registered `IGxPProductAuditVerifier` implementations in ordinal schema-name order alongside `kernel.audit_entries`. `AllocateProductAuditVerifier` executes under `cadence_allocate_role` with `cadence.blinding_scope = 'allocate'` and emits strictly redacted aggregate diagnostics without exposing payload or participant identifiers.

## 5. Consequences & Trade-offs

- **Positive Impact:** Full 10-schema tamper detection (`kernel`, `core`, `allocate`, `assure`, `atlas`, `beacon`, `blueprint`, `folio`, `lens`, `vigil`), zero cross-schema leaks, fork-free concurrent writes, and backward-compatible `SchemaResults` reporting in `CoreAuditIntegrityResponse`.
- **Negative Impact / Technical Debt:** Per-`(schema, tenant_id, EntityName)` advisory locks serialize concurrent appends to the same entity stream within a tenant; this is acceptable and expected for linear cryptographic chains.
- **Mitigation Strategy:** Advisory locks are transaction-scoped (`pg_advisory_xact_lock`) and scoped per `(schema, tenant_id, entityName)` so independent tenants, schemas, and entity types execute in parallel without contention.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `Cadence.Core.Domain`, `Cadence.Database`, `Cadence.Core.GxP`, `Cadence.Platform.Host`, and all 8 GxP product modules (`Allocate`, `Assure`, `Atlas`, `Beacon`, `Blueprint`, `Folio`, `Lens`, `Vigil`).
- **Verification Plan:** Validated by real-PostgreSQL Testcontainers integration tests (`PerSchemaMerkleAuditPostgresTests`, `AllocateBlindingIsolationPostgresTests`, `AssureModuleIntegrationTests`), architecture boundary & ratchet tests (`Cadence.Architecture.Tests`, `Cadence.ArchitectureTests`), and ADR/OpenAPI/parity validation scripts.

# ADR-PLATFORM-20261220-worm-audit-checkpoint-custody-and-multi-schema-sealing: Independent S3/WORM Audit Checkpoint Custody, Cryptographic Seal Verification, and Decoupled Multi-Schema Sealing

- **ID:** ADR-PLATFORM-20261220-worm-audit-checkpoint-custody-and-multi-schema-sealing
- **Date:** 2026-12-20
- **Last-Revised:** 2026-12-20
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Data Integrity, Blinding/RLS
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2250, ADR-2449, ADR-2515, ADR-2601, ADR-2668, ADR-SECURITY-20261212-asymmetric-audit-checkpoints-and-unified-legal-hold-guard
- **Enforced-By:** tests/Cadence.UnitTests/Platform/AuditCheckpointCustodyAndVerificationTests.cs, tests/Cadence.IntegrationTests/Kernel/AuditCheckpointCustodyAndMultiSchemaSealingPostgresTests.cs, tests/Cadence.IntegrationTests/Kernel/PlatFeat703PostgresQualificationTests.cs, tests/architecture/Cadence.Architecture.Tests.csproj
- **Authors:** @cadence-architecture
- **Deciders:** @cadence-architecture

---

## 1. Context & Problem Statement

`PLAT-FEAT-703` (`PRD-SYS-001`, 21 CFR Part 11 / ALCOA+) requires that tamper-evident audit chains be periodically sealed with asymmetric cryptographic signatures and anchored into independent WORM custody so that even a compromised database administrator cannot silently rewrite historical audit records or seals.

Prior to this decision, four structural gaps remained:

1. **No Independent Durable Custody**: `LoggingAuditCheckpointCustodySink` was the sole registered `IAuditCheckpointCustodySink`, logging checkpoint metadata to stdout with no WORM object storage and no fail-closed startup guard outside `Development`/`Testing`.
2. **Metadata-Only Seal Verification**: `KernelAuditChainVerifier`, `KernelAuditChainInspectionService`, and `PlatformDurableAuditVerifier` inspected only `(Sequence, TipHash)` on `kernel.audit_chain_seals` without cryptographically verifying `signature_base64`, `key_id`, `algorithm`, or `envelope_version` against an explicit trust store supporting key rotation.
3. **Kernel-Only Sealing & Unwired `Platform.Host` Scheduler**: `kernel.audit_chain_seals` enforced uniqueness on `(tenant_id, sequence)` alone (preventing multiple schemas from sealing independently), `KernelAuditChainSealer` only sealed `kernel.audit.{tenantId}`, and `KernelAuditSealingService` was not registered in `Cadence.Platform.Host`.
4. **Blinding Safety Across Product Schemas**: Product schema audit verification (`allocate` in particular) must remain strictly blinded when producing multi-schema audit checkpoint summaries.

## 2. Decision Drivers & Constraints

- **Driver 1 (21 CFR Part 11 & ALCOA+ Tamper Evidence):** Signed checkpoint envelopes must be persisted to independent S3/MinIO WORM storage (Object Lock `Compliance` or `Governance`, conditional `IfNoneMatch = "*"`, SHA-256 checksum verification) before the corresponding seal row is recorded in PostgreSQL, and verification must fail closed on any signature or metadata tampering.
- **Driver 2 (Zero-Downtime Key Rotation):** Historical seals signed with retired ECDSA P-256 keys must remain verifiable via an explicit trust store (`CADENCE_AUDIT_CHECKPOINT_RETIRED_PUBLIC_KEYS_JSON`) without weakening active signing key separation.
- **Driver 3 (2+8 Architectural Boundaries):** `Cadence.Kernel.Persistence` must remain strictly free of `AWSSDK.S3`, `Cadence.Storage`, `Cadence.Security`, and product module references; multi-schema sealing must compose through abstractions in `Cadence.Kernel.Abstractions`.
- **Driver 4 (Blinding & Forced Tenant RLS):** Per-schema seal metadata for `allocate` must never include arm, treatment, kit, or subject-identifying details, and `kernel.audit_chain_seals` must preserve forced Tenant RLS and `KA001` insert-only immutability.

## 3. Options Considered

### Option 1: Direct S3 & Product References Inside `Cadence.Kernel.Persistence`

- **Overview:** Reference `AWSSDK.S3` and product `DbContext` types directly inside `KernelAuditChainSealer`.
- **Pros:**
  - Fewer abstraction interfaces.
- **Cons:**
  - Violates the 2+8 architecture boundary enforced by `Cadence.Architecture.Tests`.
  - Couples Kernel persistence to cloud storage SDKs and product internals.

### Option 2: Storage-Layer WORM Custody, Security Trust Store, and Decoupled `IAuditCheckpointChainSource` Composition (Selected)

- **Overview:** Implement `S3WormAuditCheckpointCustodySink` and `AuditCheckpointCustodyStartupCheck` in `Cadence.Storage`; implement `IAuditCheckpointTrustStore` and `IAuditCheckpointVerifier.VerifySignature` in `Cadence.Security`; evolve `kernel.audit_chain_seals` via a forward-only EF Core migration to unique key `(tenant_id, chain_id, sequence)` with RLS-safe backfill; decouple multi-schema sealing via `IAuditCheckpointChainSource` (`PlatformProductAuditCheckpointSource` in `Cadence.Platform.Host`); and register `KernelAuditSealingService` (with `KernelLeaderLock`) in `Cadence.Platform.Host`.
- **Pros:**
  - Preserves all 2+8 dependency boundaries with zero product modifications.
  - Fails closed at startup outside `Development`/`Testing` when independent WORM custody is not configured.
  - Cryptographically verifies active and retired key signatures in both Kernel and Platform audit verifiers.
  - Guarantees blinding redaction for `allocate` checkpoints at both seal-capture and verification time.
- **Cons:**
  - Adds `CADENCE_AUDIT_CHECKPOINT_CUSTODY_*` and `CADENCE_AUDIT_CHECKPOINT_RETIRED_PUBLIC_KEYS_JSON` deployment configuration surface.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 satisfies every GxP, blinding, key-rotation, and fail-closed custody requirement of `PLAT-FEAT-703` while maintaining clean separation between Kernel abstractions, Storage S3/WORM adapters, Security cryptographic verification, and `Platform.Host` composition.

## 5. Consequences & Trade-offs

- **Positive Impact:** Independent WORM custody is enforced before seal persistence; forged or modified seal rows fail closed with `Status = "tampered"`; retired ECDSA P-256 keys remain verifiable across rotations; all active platform/product audit chains are periodically sealed under leader election in `Platform.Host`.
- **Negative Impact / Technical Debt:** Non-Development/Testing environments must explicitly configure an S3/MinIO WORM custody bucket (minimum 365-day Object Lock retention). Additionally, for non-kernel product schemas, online `VerifySchemaSealsAsync` verifies cryptographic signatures and tail truncation (`seal.Sequence <= entryCount`) on every persisted seal row and compares the terminal RFC 6962 Merkle root when `seal.Sequence == entryCount`, but does not recompute historical prefix Merkle roots for older seals below the current head (`seal.Sequence < entryCount`). This is an intentional trade-off to preserve zero product-module modifications and strict `allocate` blinding boundaries (`IGxPProductAuditVerifier` exposes only verified count and terminal root).
- **Mitigation Strategy:** `TestSecurityContext.UseTestAuditCheckpointCustody()` and `TestHostSettings.UseTestPlatformHostSettings()` provide deterministic test defaults, while `AuditCheckpointCustodyStartupCheck` emits clear configuration diagnostics for operators. For product chains, full historical prefix verification against earlier seals is provided by offline audit against the immutable S3 WORM checkpoints (while the Kernel chain verifies every historical seal hash inline); if online historical product-prefix verification is required in the future, `IGxPProductAuditVerifier` can be extended with RFC 6962 consistency proofs or per-sequence prefix root recomputation.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `Cadence.Kernel.Abstractions`, `Cadence.Storage`, `Cadence.Security`, `Cadence.Kernel.Api`, `Cadence.Kernel.Persistence`, `Cadence.Platform.Host`, `Cadence.Kernel.Host`, `Cadence.Testing`.
- **Verification Plan:**
  - Unit tests in `tests/Cadence.UnitTests/Platform/AuditCheckpointCustodyAndVerificationTests.cs` covering `S3WormAuditCheckpointCustodySink`, `AuditCheckpointCustodyStartupCheck`, `AuditCheckpointTrustStore`, `PlatformProductAuditCheckpointSource`, and `PlatformDurableAuditVerifier`.
  - Live PostgreSQL 18 integration tests in `tests/Cadence.IntegrationTests/Kernel/AuditCheckpointCustodyAndMultiSchemaSealingPostgresTests.cs` and `tests/Cadence.IntegrationTests/Kernel/PlatFeat703PostgresQualificationTests.cs` covering migration upgrade/backfill, forced RLS + `KA001` guards, cryptographic seal tamper detection, retired key rotation, multi-schema sealing with custody-failure retry, and `Platform.Host` leader-elected sealing composition.
  - Architecture boundary enforcement via `tests/architecture/Cadence.Architecture.Tests.csproj` and `tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`.

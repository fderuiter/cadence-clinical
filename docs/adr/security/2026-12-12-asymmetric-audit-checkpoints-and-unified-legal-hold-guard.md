# ADR-SECURITY-20261212-asymmetric-audit-checkpoints-and-unified-legal-hold-guard: Asymmetric Signed Audit Checkpoints and Unified Fail-Closed Kernel Legal-Hold Guard

- **ID:** ADR-SECURITY-20261212-asymmetric-audit-checkpoints-and-unified-legal-hold-guard
- **Date:** 2026-12-12
- **Last-Revised:** 2026-12-12
- **Status:** Accepted
- **Category:** security
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Data Integrity, Blinding/RLS
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2449, ADR-2515, ADR-2668, ADR-SECURITY-20261209-deferred-sig-token-enlistment-and-keyed-hmac-receipts
- **Enforced-By:** tests/Cadence.UnitTests/Platform/PlatFeat703AuditAndSignaturesQualificationTests.cs, tests/Cadence.IntegrationTests/Kernel/PlatFeat703PostgresQualificationTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001`, 21 CFR Part 11, ICH E6(R3), and `PLAT-FEAT-703` (`bc-03-audit-and-signatures.md`), Cadence Clinical's regulated audit trail and disposition lifecycle require two cryptographic and governance controls beyond intra-database hash chaining:

1. **Externalizable, Independently Verifiable Audit Checkpoints (Req 5):** A database-local hash chain alone cannot detect tail truncation (`1..11` presented instead of `1..12`) or full-chain rewrite by a privileged database operator. Operators and inspectors must be able to verify exported audit streams offline without database access against an asymmetrically signed checkpoint anchored in external custody.
2. **Unified Fail-Closed Legal-Hold Guard (Req 8):** Study-level holds (`kernel.studies.legal_hold_active`) and explicit tenant/study/subject/record-class holds must uniformly block destructive identity erasure (`EraseIdentity`), physical deletion of regulated entities (`GxPAuditInterceptor`), and destructive signature-token cleanup (`PostgresSigTokenUseStore`), failing closed whenever hold state cannot be positively confirmed.

## 2. Decision Drivers & Constraints

- **Offline Public-Key Verification:** Checkpoint verification must require only the signed `AuditCheckpointEnvelope`, the exported `AuditEvidenceEntry` stream, and an independently supplied ECDSA P-256 public key PEM—never database credentials or private signing keys.
- **Fail-Closed Key Hygiene:** Non-development hosts must reject startup if `CADENCE_AUDIT_CHECKPOINT_PRIVATE_KEY_PEM`, `CADENCE_AUDIT_CHECKPOINT_PUBLIC_KEY_PEM`, and `CADENCE_AUDIT_CHECKPOINT_KEY_ID` are not explicitly configured.
- **Single-Schema Authority & Forced RLS:** `kernel.legal_holds` and `kernel.disposition_decisions` must live strictly in the `kernel` schema with forced PostgreSQL Tenant RLS (`EnableTenantIsolation`), insert-only `KA001` triggers (`CreateInsertOnlyGuards`), and zero cross-schema SQL joins, synchronizing study holds directly with `kernel.studies.legal_hold_active`.
- **Soft-Retirement Invariant:** Regulated `IGxPAuditable` entities must not be physically deleted; only explicitly marked `[EligibleNonRegulatedCopy]` entities may be physically deleted after hold-clearance and immutable `DispositionDecisionRecord` retention.

## 3. Options Considered

### Option 1: Symmetric HMAC Checkpoints and Per-Service Hold Flags

- **Overview:** Sign audit checkpoints with a shared symmetric HMAC secret and maintain independent legal-hold tables in each product schema.
- **Pros:**
  - ✅ Simpler key provisioning using a single shared secret.
- **Cons:**
  - ❌ Any verifier with the verification key can also forge checkpoints, violating non-repudiation for external inspectors.
  - ❌ Duplicated study hold flags across product schemas risk split-brain divergence from `kernel.studies.legal_hold_active`.

### Option 2: ECDSA-P256-SHA256 Signed Checkpoints and Unified Kernel Legal-Hold Guard (Selected)

- **Overview:** Sign each `KernelAuditChainSealer` checkpoint using `ECDSA-P256-SHA256` (`cadence.kernel.audit-checkpoint/v1`) via `AsymmetricAuditCheckpointSigner` and `AuditCheckpointKeyStartupCheck`, persist additive checkpoint metadata on `kernel.audit_chain_seals`, dispatch envelopes to `IAuditCheckpointCustodySink`, and expose a pure DB-free `AuditCheckpointVerifier`. Centralize legal holds in insert-only `kernel.legal_holds` and `kernel.disposition_decisions` tables synchronized with `Study.SetLegalHold(bool)`, enforced fail-closed via `ILegalHoldGuard` across `EraseIdentity`, `GxPAuditInterceptor` (`GxPDeletionDispositionGuard`), and `PostgresSigTokenUseStore`.
- **Pros:**
  - ✅ External inspectors verify audit streams offline with only the public key PEM; tail truncation, missing/swapped sequences, altered fields, and broken predecessor links are deterministically rejected.
  - ✅ Single authoritative study legal-hold state in `kernel.studies.legal_hold_active` with zero cross-schema joins.
  - ✅ Fail-closed enforcement guarantees legal holds always win over scheduled erasure or disposition.
- **Cons:**
  - ❌ Requires ECDSA P-256 PEM key provisioning in non-development environments (`CADENCE_AUDIT_CHECKPOINT_*`).

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Option 2 satisfies 21 CFR Part 11 non-repudiation, offline inspection verification, and fail-closed legal-hold precedence while preserving Cadence's single-schema Kernel authority and forced Tenant RLS invariants.

## 5. Consequences & Trade-offs

- **Positive Impact:** Independent inspectors can cryptographically verify exported audit trails without database access; destructive identity erasure, regulated entity deletion, and signature-token pruning fail closed whenever an active or unconfirmed legal hold exists.
- **Negative Impact / Technical Debt:** Deployment pipelines outside `Development` must provision and rotate `CADENCE_AUDIT_CHECKPOINT_PRIVATE_KEY_PEM`, `CADENCE_AUDIT_CHECKPOINT_PUBLIC_KEY_PEM`, and `CADENCE_AUDIT_CHECKPOINT_KEY_ID`.
- **Mitigation Strategy:** `AuditCheckpointKeyStartupCheck` enforces fail-closed startup validation outside `Development`, `.env.example` and `docs/ENVIRONMENT_VARIABLES.md` document all variables, and unit + live PostgreSQL 18 qualification suites verify every failure mode in CI.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Evidence/AuditCheckpointContracts.cs`, `Governance/LegalHoldContracts.cs`, `Governance/LegalHoldCommands.cs`
  - `packages/security/src/Audit/AuditCheckpointCrypto.cs`, `AuditCheckpointVerifier.cs`, `DependencyInjection/CadenceSecurityServiceCollectionExtensions.cs`
  - `packages/kernel/src/Cadence.Kernel.Persistence/Audit/KernelAuditChainSealer.cs`, `KernelAuditCheckpointReader.cs`, `Governance/KernelLegalHoldGuard.cs`, `Governance/LegalHoldRecords.cs`, `Governance/LegalHoldConfigurations.cs`
  - `packages/kernel/src/Cadence.Kernel.Application/Governance/LegalHoldCommandHandlers.cs`, `Identity/IdentityVaultHandlers.cs`
  - `packages/kernel/src/Cadence.Kernel.Api/KernelAuditCheckpointEndpoints.cs`, `KernelLegalHoldEndpoints.cs`, `KernelEvidenceAuditEndpoints.cs`
  - `packages/database/src/GxPAuditInterceptor.cs`, `GxPDeletionDispositionGuard.cs`, `Signatures/PostgresSigTokenUseStore.cs`
- **Verification Plan:**
  - Unit qualification suite: `tests/Cadence.UnitTests/Platform/PlatFeat703AuditAndSignaturesQualificationTests.cs`.
  - Live PostgreSQL 18 qualification suite: `tests/Cadence.IntegrationTests/Kernel/PlatFeat703PostgresQualificationTests.cs`.
  - Governance & CI gates: `AdrGovernanceTests`, `ParityLedgerGovernanceTests`, `cadence check adrs`, `cadence check openapi`, `cadence check schema-doc`.

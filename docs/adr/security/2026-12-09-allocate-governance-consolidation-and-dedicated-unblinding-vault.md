# ADR-SECURITY-20261209-allocate-governance-consolidation-and-dedicated-unblinding-vault: Allocate Governance Consolidation and Dedicated Unblinding Vault

- **ID:** ADR-SECURITY-20261209-allocate-governance-consolidation-and-dedicated-unblinding-vault
- **Date:** 2026-12-09
- **Last-Revised:** 2026-12-09
- **Status:** Accepted
- **Category:** security
- **Scope:** Allocate, Core
- **GxP-Impact:** Blinding/RLS, 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2640, ADR-2664
- **Related-ADRs:** ADR-2515, ADR-2640, ADR-2664
- **Enforced-By:** tests/Cadence.UnitTests/Allocate/AllocateBlindingAndCustodyUnitTests.cs, tests/Cadence.IntegrationTests/Allocate/AllocateModuleIntegrationTests.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Cadence Allocate previously maintained parallel randomization and supply custody stacks: a legacy deterministic modulo randomization service (`AllocateRandomizationService`) and custody service (`AllocateSupplyCustodyService`) alongside the governed scheme engine (`AllocateSchemeGovernanceService`) and IP kit service (`AllocateIpKitService`). Additionally, emergency unblinding decrypted treatment arms before committing disclosure evidence, lacked an append-only attempt ledger, and static RBAC still granted `randomization_scheme:read` to `ROLE_SPONSOR_DM` and `ROLE_AUDITOR_CANONICAL` and `ip_kit_inventory:seed` to `ROLE_SYSADMIN` and `ROLE_SPONSOR_DM`. This violates `PRD-SUB-001`, `PRD-SUB-003`, `PRD-SUB-004`, `PRD-SCM-006`, and Platform Blinding Contract `BC-04` (`K-AUTH-4`, `K-PROV-1`, `K-SCOPE-1`).

## 2. Decision Drivers & Constraints

- **Driver 1:** Eliminate deterministic modulo treatment assignment and dual persistence stores (`PRD-SUB-001`, `PRD-SUB-003`, `PRD-SUB-004`).
- **Driver 2:** Enforce post-commit decryption, single-use `X-Sig-Token` attestation replay protection, append-only attempt evidence, and 60-second opaque safety notification commitment (`K-AUTH-4`, `K-PROV-1`).
- **Driver 3:** Enforce least-privilege blinding RBAC and block ordinary product service identities and participants from `allocate.unblind.*` and `allocate.treatment_arm.*` (`K-AUTH-4`, `K-SCOPE-1`).
- **Driver 4:** Protect IP kit `TreatmentArm` values at rest with AES-256-GCM encryption and require Part 11 signature attestation for kit inventory seeding (`PRD-SCM-006`).

## 3. Options Considered

### Option 1: Consolidate onto Governed Engine + Dedicated Unblinding Vault + Least-Privilege RBAC Ratchet (Selected)

- **Overview:** Retire `AllocateRandomizationService`, `AllocateSupplyCustodyService`, and `AllocateUnblindingService`; introduce `AllocateUnblindingVault` operating directly against `AllocateSubjectAllocation`; add append-only `allocate_unblinding_attempts` with PostgreSQL forced RLS, restrictive blinding barrier, and `23000` immutability triggers; block ordinary product service identities in `DefaultGxPAuthorityEvaluator`; ratchet `PermissionMatrix.Execution.cs` and `permission-matrix.baseline.txt`; redact `Arms` from `RandomizationSchemeResponse`; encrypt `AllocateIpKitItem.TreatmentArm` at rest; require `X-Sig-Token` on `seed-inventory`.
- **Pros:**
  - Satisfies `PRD-SUB-001`, `PRD-SUB-003`, `PRD-SUB-004`, `PRD-SCM-006`, and `BC-04` (`PLAT-FEAT-704`) end-to-end.
  - Eliminates dual randomization/custody codepaths and closes plaintext blinding leakage vectors.
- **Cons:**
  - Requires EF Core migration for `allocate_unblinding_attempts`, `AllocateUnblindingEvent` FK re-targeting, and `TreatmentArm` ciphertext column widening.

### Option 2: Patch Legacy Services in Place

- **Overview:** Retain dual services and add incremental patches to `AllocateUnblindingService`.
- **Pros:**
  - Smaller immediate diff.
- **Cons:**
  - Leaves deterministic modulo assignment and split allocation stores in production, creating permanent blinding and audit divergence risk.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Consolidating onto the single governed engine and dedicated `AllocateUnblindingVault` enforces uniform cryptographic blinding, post-commit disclosure evidence, and least-privilege authority boundaries required by `PRD-SUB-001`, `PRD-SUB-003`, `PRD-SUB-004`, and `PRD-SCM-006`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Single authoritative randomization/custody persistence model, post-commit emergency unblinding decryption, append-only attempt auditability, and shrink-only RBAC ratchet.
- **Negative Impact / Technical Debt:** Legacy `/api/v1/allocate/schemes`, `/randomizations`, `/allocations`, and `/supply/*` routes are retired in favor of `/randomization/schemes`, `/subjects/{subjectId}/randomize`, `/rtsm/kits/*`, and `/unblinding/*`.
- **Mitigation Strategy:** Full unit, HTTP integration, PostgreSQL RLS isolation, and architecture ratchet test coverage.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/security`, `platform/core/Cadence.Core.GxP`, `products/allocate/Cadence.Products.Allocate`, `products/allocate/Cadence.Products.Allocate.Contracts`, `tests/`.
- **Verification Plan:** Verified via `AllocateBlindingAndCustodyUnitTests`, `AllocateSchemeGovernanceTests`, `AllocateIpKitServiceTests`, `AllocateDbContextModelSyncTests`, `AllocateModuleIntegrationTests`, `AllocateBlindingIsolationPostgresTests`, `Cadence.ArchitectureTests`, and `Cadence.Architecture.Tests`.

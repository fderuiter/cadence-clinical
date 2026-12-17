# ADR-SECURITY-20261216-shard-architecture-baselines-and-retire-dead-rbac-grants: Shard Architecture Baselines and Retire Dead Static RBAC Grants

- **ID:** ADR-SECURITY-20261216-shard-architecture-baselines-and-retire-dead-rbac-grants
- **Date:** 2026-12-16
- **Last-Revised:** 2026-12-16
- **Status:** Accepted
- **Category:** security
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2532
- **Enforced-By:** tests/Cadence.ArchitectureTests/Architecture/PermissionMatrixSentinelTests.cs, tests/Cadence.ArchitectureTests/Architecture/PrdRequirementCoverageTests.cs, packages/cli/src/Services/PermissionMatrixRatchetService.cs, packages/cli/src/Services/BaselineRatchetService.cs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Two architecture ratchet baselines (`permission-matrix.baseline.txt` with 1,396 entries and the canonical requirement-coverage baseline with 137 entries) remained monolithic files, causing frequent merge conflicts across parallel domain PRs and obscuring per-domain ownership. Additionally, `PermissionMatrix` accumulated 35 provably dead, zero-reference static RBAC resources (581 grants) that inflated the static authorization surface without any production or contract-test consumer, while `apps/ctms` retained 12 cross-service reflection entries (`cross-service-isolation.baseline.txt`) for eTMF filing and notification dispatch.

## 2. Decision Drivers & Constraints

- **Merge-conflict elimination:** Parallel domain PRs must not contend on single monolithic baseline files.
- **Least-privilege RBAC hygiene:** Remove provably unreferenced static role-to-permission grants while preserving every grant asserted by production code or authorization contract tests.
- **Strict shrink-only governance:** Transitioning from monolithic files to sharded directories must preserve multiset shrink-only enforcement in both xUnit sentinels and the Native-AOT `cadence` CLI (`baseline-ratchet` and `permission-matrix` gates).
- **Cross-service isolation:** Eliminate runtime `AppDomain.CurrentDomain.GetAssemblies()` reflection writes across service boundaries in favor of typed MassTransit contracts.

## 3. Options Considered

### Option 1: Retain Monolithic Baselines and Keep Unused Static RBAC Grants

- **Overview:** Leave `permission-matrix.baseline.txt` and the requirement-coverage baseline monolithic and retain dead RBAC resources in `PermissionMatrix`.
- **Pros:**
  - Zero migration effort for CLI ratchet parsers.
- **Cons:**
  - Ongoing merge conflicts across unrelated PRs.
  - Inflated static RBAC surface with dead grants that obscure active clinical permissions.

### Option 2: Shard Baselines by Owner Domain and Burn Down Zero-Risk Debt (Selected)

- **Overview:** Shard `permission-matrix` into `permission-matrix/<resource-domain>.baseline.txt` and the requirement-coverage baseline into per-prefix shards under `ArchitectureBaselines/` (`<PREFIX>.baseline.txt`), delete 35 zero-reference RBAC resources (581 grants), and replace `apps/ctms` reflection helpers with typed `EtmfDocumentFilingRequested` and `NotificationDispatchRequested` integration events.
- **Pros:**
  - Eliminates monolithic baseline merge hotspots while preserving strict shrink-only multiset verification and automatic empty-shard deletion.
  - Shrinks total architecture baseline debt from 2,162 to 1,567 entries (-27.5%) and retires `cross-service-isolation.baseline.txt` to 0.
- **Cons:**
  - Requires updating CLI ratchet services, architecture tests, and generated web permission types (`apps/web/src/canvas/generated/permissions.ts`).

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Sharding baselines by resource domain and PRD prefix aligns with existing `kernel-boundaries/` and `kernel-rule-coverage/` shards, preserves strict fail-closed shrink-only semantics, and safely removes dead RBAC grants and cross-service reflection without weakening any security or GxP invariant.

## 5. Consequences & Trade-offs

- **Positive Impact:** Smaller, owner-scoped baseline diffs; tighter static RBAC surface (`1,396 -> 815` grants); zero remaining cross-service isolation debt (`12 -> 0`); `DirectStateWriteRules` typo fixed (`3 -> 1`).
- **Negative Impact / Technical Debt:** Any future static RBAC resource removal must keep `apps/web/src/canvas/generated/permissions.ts` and `permission-matrix/<resource-domain>.baseline.txt` synchronized.
- **Mitigation Strategy:** Enforced continuously in CI via `PermissionMatrixSentinelTests`, `PrdRequirementCoverageTests`, `check permission-matrix`, and `check baseline-ratchet`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/security`, `packages/contracts`, `packages/cli`, `apps/ctms`, `apps/notifications`, `apps/web`, `tests/Cadence.ArchitectureTests`, `tests/Cadence.UnitTests`.
- **Requirement Traceability:** Supports `PRD-SYS-001` (modular service isolation, auditable GxP event dispatch, and deterministic authorization controls).
- **Verification Plan:** Verified by `Cadence.ArchitectureTests`, `Cadence.Architecture.Tests`, `Cadence.UnitTests`, `pnpm cadence check permission-matrix`, `pnpm cadence check baseline-ratchet`, `pnpm cadence check adrs`, and `pnpm -r typecheck`.

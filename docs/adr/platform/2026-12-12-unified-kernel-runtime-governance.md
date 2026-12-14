# ADR-PLATFORM-20261212-unified-kernel-runtime-governance: Unified Kernel Runtime Governance Ports and Composable Host Middleware

- **ID:** ADR-PLATFORM-20261212-unified-kernel-runtime-governance
- **Date:** 2026-12-12
- **Last-Revised:** 2026-12-14
- **Status:** Accepted
- **Category:** platform
- **Scope:** Cross-Cutting
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Blinding/RLS, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2250, ADR-2447, ADR-2490, ADR-2535, ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation
- **Enforced-By:** tests/Cadence.UnitTests/Runtime/VersionOverlapEnvelopeValidatorTests.cs, tests/Cadence.UnitTests/Runtime/ProductionReleaseEnvelopeWorkflowTests.cs, tests/Cadence.UnitTests/Packages/AlertPayloadRedactorTests.cs, tests/Cadence.IntegrationTests/Core/RuntimeGovernanceHostIntegrationTests.cs, tests/Cadence.IntegrationTests/Core/KernelRuntimeGovernancePostgresTests.cs, scripts/verify-release-envelope.mjs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Cadence Clinical's Core BC-07 Foundation requirements (`CORE-FEAT-750`, `CORE-FEAT-751`, `CORE-FEAT-752`, `CORE-FEAT-756`, `CORE-FEAT-757`, `CORE-FEAT-758`, `CORE-NFR-707`) require deterministic, auditable runtime governance across both `Cadence.Platform.Host` and `Cadence.Kernel.Host`:

1. Per-operation-family readiness gating with latched write requalification after dependency recovery (`CORE-FEAT-750`).
2. Controlled, atomic configuration activation with schema compatibility and secret-reference reachability verification that retains the last approved revision on failure (`CORE-FEAT-751`).
3. Durable authoritative state preservation across host replacement and derived-view rebuilds, refusing destructive resets during routine startup, restart, or runtime operations unless executed via an independent, dual-authorized, 21 CFR Part 11 e-signed, legal-hold-cleared disposition workflow (`CORE-FEAT-752`).
4. Digest-pinned release promotion linked to qualification evidence and configuration revisions, blocking post-qualification drift (`CORE-FEAT-756`).
5. Version-overlap compatibility envelopes and rollback readability validation preventing concurrent overlap or rollback when the predecessor cannot safely read accepted state (`CORE-FEAT-757`, `CORE-NFR-707`).
6. Fail-closed, tenant- and study/site-scoped operational evidence endpoints, append-only RLS-enforced incident history, and strict allowlist alert redaction preventing PHI/secret egress (`CORE-FEAT-758`).

This ADR resolves open specification ambiguities `CORE-AMB-711` and `CORE-AMB-721`, and links to `CORE-AMB-710` alongside `ADR-PLATFORM-20261211-multi-schema-write-authority-and-recovery-reconciliation`.

## 2. Decision Drivers & Constraints

- **Kernel Isolation & GxP Data Integrity (`PRD-SYS-001`, `PRD-SYS-003`):** All new runtime governance tables reside strictly inside the `kernel` schema with forced PostgreSQL Tenant RLS (`EnableTenantIsolation`) and insert-only `KA001` immutability triggers (`CreateInsertOnlyGuards`), with zero cross-schema SQL joins.
- **Deterministic Time & Testability:** Every timestamp uses injected `IClock`; no `DateTime.UtcNow`/`DateTimeOffset.UtcNow` calls.
- **Composable Dual-Host Reuse:** Both `Cadence.Platform.Host` (including when `PlatformHost:EnableKernelPersistence=false`) and `Cadence.Kernel.Host` must compose the same ports and middleware without circular dependencies.
- **Fail-Closed Security:** Operational readiness, incident history, and requalification endpoints must require explicit `RequireGxPCapability` grants and `IGxPScopeGuard` tenant/study/site checks, disclosing zero counts or identifiers on denial.

## 3. Options Considered

### Option 1: Per-Host Ad-Hoc Readiness and Release Scripts

- **Overview:** Implement separate readiness filters in `Cadence.Platform.Host` and `Cadence.Kernel.Host` and rely solely on CI shell scripts for release/config governance.
- **Pros:**
  - ✅ Minimal upfront abstraction.
- **Cons:**
  - ❌ Duplicates admission gating logic across hosts and risks drift between runtime enforcement and CI gates.
  - ❌ Leaves configuration activation, release promotion, and operational incident history without durable, RLS-enforced PostgreSQL audit trails.

### Option 2: Unified Kernel Runtime Governance Ports and Composable Host Middleware (Selected)

- **Overview:** Define five cohesive port families in `Cadence.Kernel.Abstractions/Runtime`, back them with three insert-only, Tenant-RLS PostgreSQL tables (`kernel.configuration_revisions`, `kernel.release_promotions`, `kernel.operational_incidents`) in `Cadence.Kernel.Persistence`, expose composable ASP.NET Core admission middleware and health checks in `Cadence.Kernel.Api/Runtime`, add strict allowlist alert redaction in `Cadence.Telemetry`, and enforce identical compatibility-envelope checks in `scripts/verify-release-envelope.mjs` and `.github/workflows/production-pipeline.yml`.
- **Pros:**
  - ✅ Single source of truth across `Cadence.Platform.Host`, `Cadence.Kernel.Host`, and CI/CD release promotion.
  - ✅ Integrates cleanly with existing `ILegalHoldGuard` and `IKernelWriteAuthorityGuard` without duplicating tables or workflows.
  - ✅ Provides complete, immutable, RLS-enforced PostgreSQL evidence for GxP inspection.
- **Cons:**
  - ❌ Introduces three additional insert-only tables in the `kernel` schema requiring migration and schema-doc synchronization.

## 4. Decision Outcome

- **Chosen Option:** Option 2 — Unified Kernel Runtime Governance Ports and Composable Host Middleware.
- **Justification:** Option 2 satisfies all seven non-backup Core BC-07 requirements (27/27 assertions), resolves `CORE-AMB-711` (coexistence, pinned promotion reproducibility, and post-write rollback readability via `VersionCompatibilityEnvelope`, `IReleasePromotionLedger`, `IVersionOverlapEnvelopeValidator`, and `scripts/verify-release-envelope.mjs`) and `CORE-AMB-721` (role-separated, scope-guarded operational evidence endpoints under `core.operations.read` / `core.operations.manage` and allowlist-redacted outbound alert payloads via `IAlertPayloadRedactor`), and preserves strict Kernel schema isolation.

## 5. Consequences & Trade-offs

- **Positive Impact:**
  - Unready write dependencies fail closed with structured RFC 9457 HTTP `503` (`K.Runtime.OperationFamilyUnready`, `Retry-After`) while unaffected read operations remain available, and writes remain latched until explicit requalification succeeds.
  - Configuration activations, release promotions, destructive disposition decisions, and operational incidents are durably recorded under forced Tenant RLS and `KA001` insert-only triggers.
  - Routine startup destructive reset flags (`Database:ResetOnStartup`, `CADENCE_DESTRUCTIVE_RESET`) and incompatible overlap/rollback envelopes are deterministically blocked before migrations or traffic.
- **Negative Impact / Technical Debt:**
  - Operators must configure six explicit repository variables (`CONFIG_REVISION_ID`, `CONFIG_REVISION_SHA256`, `RELEASE_PREDECESSOR_VERSION`, `RELEASE_MIN_COMPATIBLE_READER_VERSION`, `RELEASE_MAX_WRITER_VERSION`, `RELEASE_ACCEPTED_STATE_FORMAT`) before qualifying and promoting a release; missing variables fail closed with zero silent defaults.
  - When `PlatformHost:EnableKernelPersistence=false` (lightweight test/dev mode), operational incidents use an in-memory fallback log rather than PostgreSQL.
- **Mitigation Strategy:**
  - Release promotion uses a two-stage signed-tag lifecycle (`refs/tags/qualification-v*` → `refs/tags/v*`, both protected under `.github/rulesets/version_tags.json`):
    1. **Qualification (`.github/workflows/qualify-release-candidate.yml`, called by `ci.yml` on `qualification-vX.Y.Z`):** validates all six repository variables fail-closed, runs the timed Annex 11 PostgreSQL 18 recovery rehearsal, builds and pushes `:qualification-vX.Y.Z` / `:sha-<commit>` images once for `gateway`, `kernel-api`, `sce-python`, and `sce-r`, SLSA-attests each `@sha256:...` digest, validates `RELEASE_ENVELOPE_MANIFEST.json` via `scripts/verify-release-envelope.mjs`, and publishes an SLSA-attested immutable `qualification-vX.Y.Z` prerelease.
    2. **Production Promotion (`.github/workflows/production-pipeline.yml`, called by `ci.yml` on `vX.Y.Z`):** runs read-only `preflight-release-envelope` before any GHCR write to verify all six variables, download and SLSA-verify `RELEASE_ENVELOPE_MANIFEST.json` from `qualification-vX.Y.Z`, and validate envelope integrity; `publish-container-images` then verifies each qualified digest's GHCR SLSA attestation and promotes the exact `@sha256:...` manifest digest to `:vX.Y.Z` via `docker buildx imagetools create` without rebuilding; `publish-github-release` re-verifies the promoted digests and publishes the immutable `vX.Y.Z` GitHub Release.
  - Live PostgreSQL 18 integration tests (`KernelRuntimeGovernancePostgresTests`, `KernelSchemaPostgresTests`, `KernelCommandPipelinePostgresTests`) continuously verify RLS, `KA001` triggers, and durability.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `packages/kernel/src/Cadence.Kernel.Abstractions/Runtime/`
  - `packages/kernel/src/Cadence.Kernel.Persistence/Runtime/` & `Migrations/20261212213438_AddKernelRuntimeGovernanceTables.cs`
  - `packages/kernel/src/Cadence.Kernel.Api/Runtime/`
  - `packages/telemetry/src/AlertPayloadRedaction.cs`
  - `platform/host/Cadence.Platform.Host/` & `apps/kernel-api/src/`
  - `scripts/verify-release-envelope.mjs`, `.github/rulesets/version_tags.json`, `.github/workflows/ci.yml`, `.github/workflows/qualify-release-candidate.yml`, & `.github/workflows/production-pipeline.yml`
- **Verification Plan:**
  - Unit tests: `VersionOverlapEnvelopeValidatorTests`, `ProductionReleaseEnvelopeWorkflowTests`, `AlertPayloadRedactorTests`, `KernelDbContextModelTests`, and `node scripts/verify-release-envelope.mjs --self-test`.
  - Live PostgreSQL 18 & Host integration tests: `RuntimeGovernanceHostIntegrationTests`, `KernelRuntimeGovernancePostgresTests`, `KernelSchemaPostgresTests`, `KernelCommandPipelinePostgresTests`.
